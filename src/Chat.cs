using System;
using System.Collections.Generic;

namespace OscStats
{
    public class ChatLine
    {
        public DateTime Time;
        public string Text;
    }

    public class ChatFeatures
    {
        readonly List<ChatLine> history = new List<ChatLine>();
        readonly Queue<string> pending = new Queue<string>();
        public volatile int Version;
        int statusOffset;

        public List<ChatLine> History() { lock (history) return new List<ChatLine>(history); }

        public bool Say(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return false;
            lock (history)
            {
                if (pending.Count >= 10) return false;
                pending.Enqueue(text);
                history.Add(new ChatLine { Time = DateTime.Now, Text = text });
                if (history.Count > 100) history.RemoveAt(0);
                Version++;
                return true;
            }
        }

        public string TakePending()
        {
            lock (history) return pending.Count == 0 ? null : pending.Dequeue();
        }

        public void NextStatus() { System.Threading.Interlocked.Increment(ref statusOffset); }

        public string CurrentStatus(Config c)
        {
            if (!c.StatusOn) return null;
            List<string> messages = c.StatusMessages.FindAll(m => m.Trim().Length > 0);
            if (messages.Count == 0) return null;
            long slot = (long)(DateTime.Now - DateTime.Today).TotalSeconds / Math.Max(1, c.StatusSeconds);
            return messages[(int)((slot + statusOffset) % messages.Count)];
        }
    }
}
