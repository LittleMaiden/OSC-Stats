using System;
using System.Drawing;
using System.Windows.Forms;

namespace OscStats
{
    internal static class DecisionColors
    {
        internal static readonly Color Background = Color.FromArgb(22, 26, 34);
        internal static readonly Color Accent = Color.FromArgb(88, 101, 242);
        internal static readonly Color Text = Color.White;
        internal static readonly Color SecondaryText = Color.FromArgb(210, 218, 228);
        internal static readonly Color Button = Color.FromArgb(40, 47, 61);
        internal static readonly Color Border = Color.FromArgb(81, 90, 108);
    }

    public class PromptDialog : Form
    {
        public int Choice = -1;

        public PromptDialog(string title, string message, string[] buttons)
        {
            Text = "OSC Stats";
            FormBorderStyle = FormBorderStyle.None;
            KeyPreview = true;
            KeyDown += (sender, args) => { if (args.KeyCode == Keys.Escape) Close(); };
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            BackColor = DecisionColors.Background;
            ForeColor = DecisionColors.Text;
            Font = new Font("Segoe UI", 10f);
            AutoScaleMode = AutoScaleMode.Font;

            const int width = 480, padding = 22;
            var header = new Label
            {
                Text = title, AutoSize = true, MaximumSize = new Size(width - padding * 2, 0),
                Font = new Font("Segoe UI Semibold", 15f), Location = new Point(padding, padding)
            };
            Controls.Add(header);
            var detail = new Label
            {
                Text = message, AutoSize = true, MaximumSize = new Size(width - padding * 2, 0),
                ForeColor = DecisionColors.SecondaryText, Location = new Point(padding, header.Bottom + 10)
            };
            Controls.Add(detail);

            int y = detail.Bottom + 20;
            int right = width - padding;
            for (int i = buttons.Length - 1; i >= 0; i--)
            {
                var button = new Button
                {
                    Text = buttons[i], AutoSize = true, MinimumSize = new Size(95, 36), FlatStyle = FlatStyle.Flat,
                    BackColor = i == 0 ? DecisionColors.Accent : DecisionColors.Button,
                    ForeColor = DecisionColors.Text, UseVisualStyleBackColor = false
                };
                button.FlatAppearance.BorderColor = i == 0 ? DecisionColors.Accent : DecisionColors.Border;
                int index = i;
                button.Click += delegate { Choice = index; Close(); };
                Controls.Add(button);
                button.Size = button.PreferredSize;
                right -= button.Width;
                button.Location = new Point(right, y);
                right -= 8;
            }
            ClientSize = new Size(width, y + 36 + padding);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(DecisionColors.Accent, 2)) e.Graphics.DrawRectangle(pen, 1, 1, Width - 2, Height - 2);
        }

        public static int Ask(IWin32Window owner, string title, string message, params string[] buttons)
        {
            using (var dialog = new PromptDialog(title, message, buttons))
            {
                var parent = owner as Control;
                if (parent != null && parent.Visible)
                {
                    dialog.StartPosition = FormStartPosition.CenterParent;
                    dialog.ShowDialog(owner);
                }
                else dialog.ShowDialog();
                return dialog.Choice;
            }
        }
    }
}
