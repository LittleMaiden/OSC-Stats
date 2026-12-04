using System;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace OscStats
{
    [Flags]
    internal enum TwitchActivity { None = 0, Redeem = 1, Follow = 2, Subscription = 4, Bits = 8, HypeTrain = 16 }

    internal sealed class TwitchChatBadge
    {
        internal readonly string Url;
        internal volatile byte[] Image;
        internal int Requested;
        internal long RetryAfter;
        internal TwitchChatBadge(string url) { Url = url; }
    }

    internal sealed class TwitchChatEmote
    {
        internal readonly int Start, Length;
        internal readonly TwitchChatBadge Asset;
        internal TwitchChatEmote(int start, int length, TwitchChatBadge asset) { Start = start; Length = length; Asset = asset; }
    }

    internal sealed class TwitchChatEntry
    {
        internal readonly string User, Name, Text, Color, RewardTag, Reward;
        internal readonly TwitchChatBadge[] Badges;
        internal TwitchChatEmote[] Emotes = new TwitchChatEmote[0];
        internal string MessageId = "", ActivityId = "";
        internal TwitchActivity Activity;
        internal readonly bool Ping, FromChat, FromReward;
        internal readonly DateTime Received = DateTime.UtcNow;

        internal TwitchChatEntry(string user, string name, string text, string color, TwitchChatBadge[] badges, bool ping,
            string rewardTag = "", string reward = "", bool fromChat = true, bool fromReward = false)
        {
            User = user; Name = name; Text = text; Color = color; Badges = badges ?? new TwitchChatBadge[0]; Ping = ping;
            RewardTag = rewardTag; Reward = reward; FromChat = fromChat; FromReward = fromReward;
        }

        internal string Body { get { return Reward.Length == 0 ? Text : "redeemed " + Reward + (Text.Length == 0 ? "" : " · " + Text); } }
        internal bool Matches(string query) { return TwitchStreaming.Matches(Name + " " + Body, query); }
    }

    internal static class TwitchChatPaint
    {
        internal static readonly Color Panel = Color.FromArgb(27, 22, 35);
        static readonly Color[] Names = { Color.Plum, Color.LightSkyBlue, Color.PaleGreen, Color.PeachPuff, Color.Pink };

        internal static void Draw(Graphics g, RectangleF row, TwitchChatEntry entry, Font font)
        {
            DrawRow(g, row, entry, font, 255);
        }

        internal static void DrawRow(Graphics g, RectangleF row, TwitchChatEntry entry, Font font, int highlightOpacity)
        {
            if (entry.Ping || entry.Activity != TwitchActivity.None)
            {
                Color tint = entry.Ping ? Color.Plum : ActivityColor(entry.Activity);
                if (highlightOpacity > 0)
                    using (var highlight = new SolidBrush(Color.FromArgb(highlightOpacity, Theme.Mix(Panel, tint, 0.30)))) g.FillRectangle(highlight, row);
                using (var marker = new SolidBrush(tint)) g.FillRectangle(marker, row.X, row.Y, 3, row.Height);
            }
            float x = row.X + 7, y = row.Y + 2;
            float badgeSize = Math.Max(12, font.GetHeight(g) * 0.80f);
            foreach (TwitchChatBadge badge in entry.Badges)
            {
                byte[] image = badge.Image;
                if (image == null || x + badgeSize > row.X + row.Width / 4) continue;
                try
                {
                    using (var stream = new MemoryStream(image, false))
                    using (var bitmap = Image.FromStream(stream))
                        g.DrawImage(bitmap, x, y + 1, badgeSize, badgeSize);
                    x += badgeSize + 3;
                }
                catch (ArgumentException) { }
            }

            string body = (entry.Reward.Length > 0 && entry.Name.Length > 0 ? " " : "") + entry.Body;
            using (var wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord, FormatFlags = StringFormatFlags.LineLimit })
            using (var single = new StringFormat(StringFormat.GenericTypographic) { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            using (var white = new SolidBrush(Color.White))
            {
                if (entry.Name.Length > 0)
                {
                    string label = entry.Name + (entry.Reward.Length == 0 ? ":" : "");
                    float available = Math.Min(row.Width * 0.48f, row.Right - x);
                    float nameWidth = Math.Min(available, g.MeasureString(label, font, 2000, single).Width + 3);
                    Color fallback = Names[(entry.Name.GetHashCode() & int.MaxValue) % Names.Length];
                    using (var name = new SolidBrush(Theme.FromHex(entry.Color, fallback)))
                        g.DrawString(label, font, name, new RectangleF(x, y, nameWidth, font.GetHeight(g) + 3), single);
                    x += nameWidth + 3;
                }
                var content = new RectangleF(x, y, Math.Max(1, row.Right - x - 6), row.Height - 2);
                if (Array.Exists(entry.Emotes, emote => emote.Asset.Image != null)) DrawEmotes(g, content, entry, font, white, single, wrap);
                else g.DrawString(body.TrimStart(), font, white, content, wrap);
            }
        }

        static Color ActivityColor(TwitchActivity activity)
        {
            switch (activity)
            {
                case TwitchActivity.Redeem: return Color.Turquoise;
                case TwitchActivity.Follow: return Color.LightSkyBlue;
                case TwitchActivity.Subscription: return Color.PaleGreen;
                case TwitchActivity.Bits: return Color.Plum;
                default: return Color.Gold;
            }
        }

        static void DrawEmotes(Graphics g, RectangleF row, TwitchChatEntry entry, Font font, Brush white, StringFormat single, StringFormat wrap)
        {
            float line = font.GetHeight(g), x = row.Left, y = row.Top;
            int index = 0;
            var clip = g.Save();
            g.SetClip(row, System.Drawing.Drawing2D.CombineMode.Intersect);
            try
            {
                if (entry.Reward.Length > 0) DrawRun(g, entry.Text.Length > 0 ? "redeemed " + entry.Reward + " · " : "redeemed " + entry.Reward,
                    row, font, white, single, wrap, line, ref x, ref y);
                foreach (TwitchChatEmote emote in entry.Emotes)
                {
                    if (!DrawRun(g, entry.Text.Substring(index, emote.Start - index), row, font, white, single, wrap, line, ref x, ref y)) return;
                    index = emote.Start + emote.Length;
                    using (Bitmap icon = ImageDecode.Load(emote.Asset.Image))
                    {
                        if (icon == null)
                        {
                            if (!DrawRun(g, entry.Text.Substring(emote.Start, emote.Length), row, font, white, single, wrap, line, ref x, ref y)) return;
                            continue;
                        }
                        float scale = Math.Min(line / icon.Height, line * 2 / icon.Width);
                        float width = icon.Width * scale, height = icon.Height * scale;
                        if (!Fit(row, width, line, ref x, ref y)) return;
                        g.DrawImage(icon, x, y + (line - height) / 2, width, height);
                        x += width;
                    }
                }
                DrawRun(g, entry.Text.Substring(index), row, font, white, single, wrap, line, ref x, ref y);
            }
            finally { g.Restore(clip); }
        }

        static bool DrawRun(Graphics g, string text, RectangleF row, Font font, Brush brush, StringFormat single, StringFormat wrap,
            float line, ref float x, ref float y)
        {
            foreach (Match word in Regex.Matches(text, @"\s+|\S+"))
            {
                if (char.IsWhiteSpace(word.Value[0]))
                {
                    if (x > row.Left) x = Math.Min(row.Right, x + g.MeasureString("n n", font, 2000, single).Width -
                        g.MeasureString("nn", font, 2000, single).Width);
                    continue;
                }
                float width = g.MeasureString(word.Value, font, 2000, single).Width;
                if (!Fit(row, width, line, ref x, ref y)) return false;
                if (width > row.Width)
                {
                    g.DrawString(word.Value, font, brush, new RectangleF(x, y, row.Right - x, row.Bottom - y), wrap);
                    return false;
                }
                g.DrawString(word.Value, font, brush, x, y, single);
                x += width;
            }
            return true;
        }

        static bool Fit(RectangleF row, float width, float line, ref float x, ref float y)
        {
            if (x > row.Left && x + width > row.Right) { x = row.Left; y += line; }
            return y + line * 0.85f <= row.Bottom;
        }
    }

    internal sealed class TwitchChatView : Control
    {
        readonly VScrollBar scroll = new VScrollBar { Dock = DockStyle.Right };
        TwitchChatEntry[] entries = new TwitchChatEntry[0];
        string empty = "";
        int RowHeight { get { return Theme.S(42); } }

        internal TwitchChatView()
        {
            Height = Theme.S(175);
            DoubleBuffered = true;
            TabStop = true;
            Controls.Add(scroll);
            scroll.ValueChanged += delegate { Invalidate(); };
        }

        internal void ShowEntries(TwitchChatEntry[] value, string emptyText)
        {
            entries = value;
            empty = emptyText;
            UpdateScroll(true);
            Invalidate();
        }

        void UpdateScroll(bool last)
        {
            int rows = Math.Max(1, ClientSize.Height / RowHeight);
            scroll.LargeChange = rows;
            scroll.Maximum = Math.Max(rows - 1, entries.Length - 1);
            int top = Math.Max(0, entries.Length - rows);
            scroll.Visible = top != 0;
            scroll.Value = last ? top : Math.Min(top, scroll.Value);
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); if (scroll != null) UpdateScroll(false); }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            int max = Math.Max(0, scroll.Maximum - scroll.LargeChange + 1);
            scroll.Value = Math.Max(0, Math.Min(max, scroll.Value - Math.Sign(e.Delta)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(TwitchChatPaint.Panel);
            float width = ClientSize.Width - (scroll.Visible ? scroll.Width : 0);
            if (entries.Length == 0)
            {
                using (var white = new SolidBrush(Color.White)) e.Graphics.DrawString(empty, Theme.Small, white, 7, 4);
                return;
            }
            for (int n = scroll.Value, y = 0; n < entries.Length && y + RowHeight <= ClientSize.Height; n++, y += RowHeight)
                TwitchChatPaint.Draw(e.Graphics, new RectangleF(0, y, width, RowHeight), entries[n], Theme.Small);
        }
    }
}
