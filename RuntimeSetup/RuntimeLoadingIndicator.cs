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
            ForeColor = SystemColors.Highlight;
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
            double angle = clock.Elapsed.TotalSeconds / LoadingDotPattern.CycleSeconds * 2 * Math.PI;
            double cosine = Math.Cos(angle);
            double sine = Math.Sin(angle);
            double pulse = 1 - (1 - LoadingDotPattern.MinimumScale) * (1 - cosine) / 2;
            double size = Math.Min(ClientSize.Width, ClientSize.Height) * pulse;
            foreach (LoadingDotPattern.Dot dot in LoadingDotPattern.Dots)
            {
                double x = dot.X - .5;
                double y = dot.Y - .5;
                float diameter = (float)(dot.Diameter * size);
                float left = ClientSize.Width / 2f + (float)((x * cosine - y * sine) * size) - diameter / 2;
                float top = ClientSize.Height / 2f + (float)((x * sine + y * cosine) * size) - diameter / 2;
                using (var brush = new SolidBrush(Color.FromArgb((int)Math.Round(255 * dot.Opacity), ForeColor)))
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
