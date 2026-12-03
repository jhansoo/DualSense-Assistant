using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DS5Dongle.RuntimeSetup
{
    internal sealed class RuntimeLoadingIndicator : Control
    {
        private readonly Timer timer = new Timer { Interval = 33 };
        private readonly Stopwatch clock = new Stopwatch();

        internal RuntimeLoadingIndicator()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            TabStop = false;
            timer.Tick += delegate { Invalidate(); };
        }

        internal void Start()
        {
            const uint getClientAreaAnimation = 0x1042;
            int enabled;
            if (SystemParametersInfoW(getClientAreaAnimation, 0, out enabled, 0) && enabled != 0)
            {
                clock.Start();
                timer.Start();
            }
        }

        protected override void OnPaint(PaintEventArgs args)
        {
            base.OnPaint(args);
            args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            double radius, rotation;
            OneUiProgressMotion.At(clock.Elapsed.TotalMilliseconds % OneUiProgressMotion.DurationMilliseconds, out radius, out rotation);
            double angle = rotation * Math.PI / 180;
            double cosine = Math.Cos(angle);
            double sine = Math.Sin(angle);
            double scale = Math.Min(ClientSize.Width, ClientSize.Height) / OneUiProgressMotion.Viewport;
            float diameter = (float)(OneUiProgressMotion.Diameter * scale);
            for (int dot = 0; dot < 4; dot++)
            {
                double x = dot == 1 ? radius : dot == 3 ? -radius : 0;
                double y = dot == 0 ? -radius : dot == 2 ? radius : 0;
                float left = ClientSize.Width / 2f + (float)((x * cosine - y * sine) * scale) - diameter / 2;
                float top = ClientSize.Height / 2f + (float)((x * sine + y * cosine) * scale) - diameter / 2;
                using (var brush = new SolidBrush(Color.FromArgb(dot == 1 ? OneUiProgressMotion.Green : OneUiProgressMotion.Blue)))
                    args.Graphics.FillEllipse(brush, left, top, diameter, diameter);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                timer.Dispose();
            base.Dispose(disposing);
        }

        [DllImport("user32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SystemParametersInfoW(uint action, uint parameter, out int value, uint flags);
    }
}
