using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace DS5Dongle.RuntimeSetup
{
    // The silent installer only reports its exit code. Keep the bar indeterminate until success.
    internal sealed class UpdateProgressWindow : Form
    {
        private readonly Timer animation = new Timer { Interval = 20 };
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly Label status;
        private readonly Font headingFont = new Font("Segoe UI", 13f, FontStyle.Bold);
        private readonly Font detailFont = new Font("Segoe UI", 10f);
        private bool completed;
        private bool finished;

        internal UpdateProgressWindow(string name, Version version, string initialStatus)
        {
            SuspendLayout();
            Text = name;
            AccessibleName = name;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            ClientSize = new Size(416, 132);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(26, 34, 46);
            ForeColor = Color.White;
            DoubleBuffered = true;
            Controls.Add(new Label
            {
                Text = name, Font = headingFont, Bounds = new Rectangle(22, 18, 275, 32),
                TextAlign = ContentAlignment.MiddleLeft
            });
            Controls.Add(new Label
            {
                Text = "v" + version, Font = detailFont, Bounds = new Rectangle(297, 18, 97, 32),
                TextAlign = ContentAlignment.MiddleRight, ForeColor = Color.FromArgb(112, 202, 255)
            });
            status = new Label
            {
                Text = initialStatus, Font = detailFont, Bounds = new Rectangle(23, 53, 370, 32),
                TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.FromArgb(205, 217, 231),
                AccessibleRole = AccessibleRole.StatusBar
            };
            Controls.Add(status);
            animation.Tick += delegate { Invalidate(Track); };
            ResumeLayout(true);
            animation.Start();
        }

        private Rectangle Track
        {
            get
            {
                int inset = ClientSize.Width * 25 / 416;
                return new Rectangle(inset, ClientSize.Height * 99 / 132,
                    ClientSize.Width - 2 * inset, Math.Max(1, ClientSize.Height * 6 / 132));
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Rectangle track = Track;
            using (var background = new SolidBrush(Color.FromArgb(56, 72, 91)))
                e.Graphics.FillRectangle(background, track);
            Rectangle fill = track;
            if (!completed)
            {
                fill.Width = track.Width / 3;
                double phase = clock.Elapsed.TotalSeconds * 2 * Math.PI / 1.8;
                fill.X += (int)((track.Width - fill.Width) * (1 - Math.Cos(phase)) / 2);
            }
            using (var accent = new SolidBrush(Color.FromArgb(73, 183, 255)))
                e.Graphics.FillRectangle(accent, fill);
        }

        internal void SetStatus(string message, bool installed = false)
        {
            status.Text = message;
            completed = installed;
            if (completed)
                animation.Stop();
            Refresh();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (!finished && e.CloseReason == CloseReason.UserClosing)
                e.Cancel = true;
        }

        internal void Finish()
        {
            finished = true;
            Close();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                animation.Dispose();
                headingFont.Dispose();
                detailFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
