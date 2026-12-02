// Chat tab (C# 5): speech-to-text transcript, a translator, and rotating chatbox status messages.
//  - Speech: Windows' online dictation (best; needs Settings → Privacy & security → Speech → Online speech
//    recognition), or Windows' offline desktop speech engine (no internet, fewer languages).
//  - Translator: MyMemory (free, no key), DeepL (your API key) or LibreTranslate (your server / key).
//  - Status: your own messages that take turns as the {status} chatbox line.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Windows.Foundation;

namespace OscStats
{
    public static class Langs
    {
        // code (ISO 639-1, as used by MyMemory / LibreTranslate), name
        public static readonly string[][] List = {
            new[] { "ar", "Arabic" }, new[] { "bg", "Bulgarian" }, new[] { "zh", "Chinese" }, new[] { "cs", "Czech" }, new[] { "da", "Danish" },
            new[] { "nl", "Dutch" }, new[] { "en", "English" }, new[] { "et", "Estonian" }, new[] { "fi", "Finnish" }, new[] { "fr", "French" },
            new[] { "de", "German" }, new[] { "el", "Greek" }, new[] { "hu", "Hungarian" }, new[] { "id", "Indonesian" }, new[] { "it", "Italian" },
            new[] { "ja", "Japanese" }, new[] { "ko", "Korean" }, new[] { "lv", "Latvian" }, new[] { "lt", "Lithuanian" }, new[] { "nb", "Norwegian" },
            new[] { "pl", "Polish" }, new[] { "pt", "Portuguese" }, new[] { "ro", "Romanian" }, new[] { "ru", "Russian" }, new[] { "sk", "Slovak" },
            new[] { "sl", "Slovenian" }, new[] { "es", "Spanish" }, new[] { "sv", "Swedish" }, new[] { "th", "Thai" }, new[] { "tr", "Turkish" },
            new[] { "uk", "Ukrainian" }, new[] { "vi", "Vietnamese" } };

        public static string Name(string code)
        {
            if (string.IsNullOrEmpty(code) || code == "auto") return "Detect";
            foreach (string[] l in List) if (l[0] == code) return l[1];
            return code;
        }
    }

    // ---------------------------------------------------------------- speech to text
    public class Transcriber
    {
        public event Action<string> Partial, Final;
        public volatile string Status = "Off";
        public volatile bool Running;
        public string Engine = "", Language = "";
        // offline engine: results below this confidence are dropped (0..1), your own phrases, and mic auto gain
        public volatile float MinConfidence = 0.5f;
        public volatile string LastRejected = "";   // the last thing the filter dropped (shown on the Chat tab)
        public List<string> Phrases = new List<string>();
        public bool AutoGain = true;

        Windows.Media.SpeechRecognition.SpeechRecognizer online;
        System.Speech.Recognition.SpeechRecognitionEngine offline;

        public static List<string> OfflineLanguages()
        {
            List<string> l = new List<string>();
            try { foreach (System.Speech.Recognition.RecognizerInfo r in System.Speech.Recognition.SpeechRecognitionEngine.InstalledRecognizers()) if (!l.Contains(r.Culture.Name)) l.Add(r.Culture.Name); }
            catch { }
            return l;
        }

        public static List<string> OnlineLanguages()
        {
            List<string> l = new List<string>();
            try { foreach (Windows.Globalization.Language g in Windows.Media.SpeechRecognition.SpeechRecognizer.SupportedTopicLanguages) l.Add(g.LanguageTag); }
            catch { }
            return l;
        }

        MicCapture mic;
        MicInfo micInfo;

        // engine: "online", "offline" or "auto" (online, falling back to offline)
        // micName: "" = Windows' default microphone; another mic means the offline engine (online can't pick a mic)
        public void Start(string engine, string language, string micName)
        {
            Stop();
            Engine = engine; Language = language;
            micInfo = null;
            string micNote = "";
            if (!string.IsNullOrEmpty(micName))
            {
                micInfo = Mics.List().Find(m => m.Name == micName);
                if (micInfo == null) micNote = " · “" + micName + "” isn't connected, using Windows' default mic";
                else if (engine != "offline") { micNote = " · using the offline engine for the chosen mic (online speech always uses Windows' default mic)"; engine = "offline"; }
            }
            string why = null;
            if (engine != "offline")
            {
                why = StartOnline(language);
                if (why == null) { Running = true; Status = "Listening (Microsoft online, " + language + ", Windows' default mic)" + micNote; return; }
                if (engine == "online") { Status = why; return; }
            }
            string w2 = StartOffline(language);
            string micName2 = micInfo != null ? micInfo.Name : "Windows' default mic";
            if (w2 == null) { Running = true; Status = "Listening (offline, " + offlineLang + ", " + micName2 + ")" + (why != null ? " · online speech unavailable: " + why : "") + micNote; return; }
            Status = (why != null ? why + " · " : "") + w2;
        }

        public void Stop()
        {
            Running = false;
            try { if (online != null) { Wait(online.ContinuousRecognitionSession.StopAsync()); online.Dispose(); } } catch { }
            try { if (offline != null) { offline.RecognizeAsyncCancel(); offline.Dispose(); } } catch { }
            try { if (mic != null) mic.Dispose(); } catch { }
            online = null; offline = null; mic = null;
            Status = "Off";
        }

        string StartOnline(string language)
        {
            try
            {
                Windows.Media.SpeechRecognition.SpeechRecognizer r = new Windows.Media.SpeechRecognition.SpeechRecognizer(new Windows.Globalization.Language(language));
                r.Constraints.Add(new Windows.Media.SpeechRecognition.SpeechRecognitionTopicConstraint(Windows.Media.SpeechRecognition.SpeechRecognitionScenario.Dictation, "dictation"));
                Windows.Media.SpeechRecognition.SpeechRecognitionCompilationResult cr = Wait(r.CompileConstraintsAsync());
                if (cr.Status != Windows.Media.SpeechRecognition.SpeechRecognitionResultStatus.Success) { r.Dispose(); return "Microsoft online speech: " + cr.Status; }
                r.ContinuousRecognitionSession.AutoStopSilenceTimeout = TimeSpan.FromDays(1);
                r.HypothesisGenerated += (s, e) => { Action<string> p = Partial; if (p != null) p(e.Hypothesis.Text); };
                r.ContinuousRecognitionSession.ResultGenerated += (s, e) =>
                {
                    if (e.Result.Status != Windows.Media.SpeechRecognition.SpeechRecognitionResultStatus.Success) return;
                    if (e.Result.Confidence == Windows.Media.SpeechRecognition.SpeechRecognitionConfidence.Rejected) return;
                    string t = (e.Result.Text ?? "").Trim();
                    Action<string> f = Final; if (t.Length > 0 && f != null) f(t);
                };
                r.ContinuousRecognitionSession.Completed += (s, e) =>
                {
                    // ended (silence, network): start it again while it's meant to be on
                    if (!Running || online != r) return;
                    ThreadPool.QueueUserWorkItem(delegate { try { Wait(r.ContinuousRecognitionSession.StartAsync()); } catch { Status = "Online speech stopped (" + e.Status + ")"; } });
                };
                Wait(r.ContinuousRecognitionSession.StartAsync());
                online = r;
                return null;
            }
            catch (Exception e)
            {
                if ((uint)e.HResult == 0x80045509) return "Online speech recognition is off in Windows (Settings → Privacy & security → Speech)";
                return "Microsoft online speech: " + e.Message;
            }
        }

        string offlineLang;
        string StartOffline(string language)
        {
            try
            {
                List<string> langs = OfflineLanguages();
                if (langs.Count == 0) return "No offline speech languages are installed (Settings → Time & language → Speech)";
                string use = langs.Contains(language) ? language : (langs.Find(l => l.StartsWith(language.Split('-')[0])) ?? langs[0]);
                offlineLang = use;
                System.Speech.Recognition.SpeechRecognitionEngine eng = new System.Speech.Recognition.SpeechRecognitionEngine(new CultureInfo(use));
                eng.LoadGrammar(new System.Speech.Recognition.DictationGrammar { Name = "dictation" });
                // your own phrases (Chat tab): recognised exactly when you say them
                List<string> ph = Phrases.FindAll(p => p.Trim().Length > 0).ConvertAll(p => p.Trim());
                if (ph.Count > 0)
                {
                    System.Speech.Recognition.GrammarBuilder gb = new System.Speech.Recognition.GrammarBuilder(new System.Speech.Recognition.Choices(ph.ToArray())) { Culture = new CultureInfo(use) };
                    eng.LoadGrammar(new System.Speech.Recognition.Grammar(gb) { Name = "phrases", Priority = 1 });
                }
                // wait for a real pause before ending a sentence (not cut mid-way), no babble / silence time-outs
                try
                {
                    eng.EndSilenceTimeout = TimeSpan.FromMilliseconds(600);
                    eng.EndSilenceTimeoutAmbiguous = TimeSpan.FromMilliseconds(900);
                    eng.BabbleTimeout = TimeSpan.Zero; eng.InitialSilenceTimeout = TimeSpan.Zero;
                }
                catch { }
                if (micInfo != null)
                {
                    // the chosen microphone, recorded by us (16 kHz 16-bit mono), with automatic gain
                    mic = new MicCapture(micInfo.WaveIndex) { AutoGain = AutoGain };
                    eng.SetInputToAudioStream(mic.Stream, new System.Speech.AudioFormat.SpeechAudioFormatInfo(16000, System.Speech.AudioFormat.AudioBitsPerSample.Sixteen, System.Speech.AudioFormat.AudioChannel.Mono));
                }
                else eng.SetInputToDefaultAudioDevice();
                eng.SpeechHypothesized += (s, e) => { Action<string> p = Partial; if (p != null) p(e.Result.Text); };
                eng.SpeechRecognized += (s, e) =>
                {
                    // your phrases are trusted more; dictation guesses below the accuracy filter are dropped
                    float min = e.Result.Grammar != null && e.Result.Grammar.Name == "phrases" ? Math.Min(0.35f, MinConfidence) : MinConfidence;
                    if (e.Result.Confidence < min) { LastRejected = e.Result.Text + " (" + Math.Round(e.Result.Confidence * 100) + "%)"; return; }
                    Action<string> f = Final; if (f != null) f(e.Result.Text.Trim());
                };
                eng.RecognizeAsync(System.Speech.Recognition.RecognizeMode.Multiple);
                offline = eng;
                return null;
            }
            catch (Exception e) { return "offline speech: " + e.Message; }
        }

        static T Wait<T>(IAsyncOperation<T> op)
        {
            DateTime until = DateTime.Now.AddSeconds(15);
            while (op.Status == AsyncStatus.Started && DateTime.Now < until) Thread.Sleep(10);
            if (op.Status == AsyncStatus.Error) throw op.ErrorCode;
            if (op.Status != AsyncStatus.Completed) throw new Exception("speech " + op.Status);
            return op.GetResults();
        }
        static void Wait(IAsyncAction op)
        {
            DateTime until = DateTime.Now.AddSeconds(15);
            while (op.Status == AsyncStatus.Started && DateTime.Now < until) Thread.Sleep(10);
            if (op.Status == AsyncStatus.Error) throw op.ErrorCode;
        }
    }

    // ---------------------------------------------------------------- translator
    public static class Translator
    {
        public static readonly string[][] Providers = {
            new[] { "mymemory", "MyMemory (free, no key)" }, new[] { "deepl", "DeepL (API key)" }, new[] { "libre", "LibreTranslate (server / key)" } };

        // from: "auto" or a code from Langs; returns null and err on failure
        public static string Translate(string provider, string key, string server, string text, string from, string to, out string err)
        {
            err = null;
            if (string.IsNullOrEmpty(text)) return "";
            try
            {
                PopupMedia.EnableModernTls();
                JavaScriptSerializer js = new JavaScriptSerializer();
                if (provider == "deepl")
                {
                    if (string.IsNullOrEmpty(key)) { err = "add your DeepL API key"; return null; }
                    if (to == "th" || to == "vi") { err = Langs.Name(to) + " isn't available on DeepL"; return null; }
                    string url = key.Trim().EndsWith(":fx") ? "https://api-free.deepl.com/v2/translate" : "https://api.deepl.com/v2/translate";
                    string target = to == "en" ? "EN-US" : to == "pt" ? "PT-BR" : to.ToUpperInvariant();
                    string body = "text=" + Uri.EscapeDataString(text) + "&target_lang=" + target + (from != "auto" ? "&source_lang=" + from.ToUpperInvariant() : "");
                    string json = Post(url, body, "application/x-www-form-urlencoded", "DeepL-Auth-Key " + key.Trim());
                    Dictionary<string, object> d = js.Deserialize<Dictionary<string, object>>(json);
                    System.Collections.ArrayList tr = (System.Collections.ArrayList)d["translations"];
                    return Convert.ToString(((Dictionary<string, object>)tr[0])["text"]);
                }
                if (provider == "libre")
                {
                    string baseUrl = string.IsNullOrEmpty(server) ? "https://libretranslate.com" : server.Trim().TrimEnd('/');
                    string body = js.Serialize(new Dictionary<string, object> { { "q", text }, { "source", from }, { "target", to }, { "format", "text" }, { "api_key", key ?? "" } });
                    string json = Post(baseUrl + "/translate", body, "application/json", null);
                    Dictionary<string, object> d = js.Deserialize<Dictionary<string, object>>(json);
                    if (d.ContainsKey("error")) { err = Convert.ToString(d["error"]); return null; }
                    return Convert.ToString(d["translatedText"]);
                }
                // MyMemory: free, 5000 characters a day without an account
                string src = from == "auto" ? "Autodetect" : from;
                string tgt = to == "zh" ? "zh-CN" : to == "pt" ? "pt-BR" : to;
                string q = "https://api.mymemory.translated.net/get?q=" + Uri.EscapeDataString(text.Length > 480 ? text.Substring(0, 480) : text) + "&langpair=" + src + "%7C" + tgt;
                Dictionary<string, object> m = js.Deserialize<Dictionary<string, object>>(Get(q));
                int status = Convert.ToInt32(m["responseStatus"]);
                string res = Convert.ToString(((Dictionary<string, object>)m["responseData"])["translatedText"]);
                if (status != 200) { err = res; return null; }
                return WebUtility.HtmlDecode(res);
            }
            catch (WebException we)
            {
                HttpWebResponse r = we.Response as HttpWebResponse;
                if (r != null && (int)r.StatusCode == 403) err = "the API key was refused";
                else if (r != null && (int)r.StatusCode == 456) err = "the DeepL quota for this month is used up";
                else if (r != null && (int)r.StatusCode == 429) err = "too many requests, slow down a little";
                else err = we.Message;
                return null;
            }
            catch (Exception e) { err = e.Message; return null; }
        }

        static string Get(string url)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "OSC-Stats"; req.Timeout = 8000; req.ReadWriteTimeout = 8000;
            using (WebResponse resp = req.GetResponse()) using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd();
        }

        static string Post(string url, string body, string type, string auth)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST"; req.ContentType = type; req.UserAgent = "OSC-Stats"; req.Timeout = 8000; req.ReadWriteTimeout = 8000;
            if (auth != null) req.Headers["Authorization"] = auth;
            byte[] b = Encoding.UTF8.GetBytes(body);
            using (Stream s = req.GetRequestStream()) s.Write(b, 0, b.Length);
            using (WebResponse resp = req.GetResponse()) using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd();
        }
    }

    // ---------------------------------------------------------------- the Chat tab's engine side
    public class ChatLine { public DateTime Time; public string Text, Translation, Error; public bool Typed; }

    public class ChatFeatures
    {
        public readonly Transcriber Speech = new Transcriber();
        readonly List<ChatLine> history = new List<ChatLine>();
        public volatile int Version;                    // bumps when the history changes
        public volatile string Partial = "";           // what you're saying right now
        public volatile string TranslateStatus = "";
        volatile string pendingSay;                     // next text for the chatbox
        public volatile bool Typing;
        string runningSig;
        Config cfg;

        public ChatFeatures()
        {
            Speech.Partial += t => { Partial = t; Typing = true; };
            Speech.Final += t => { Partial = ""; Typing = false; Said(t, false); };
        }

        public List<ChatLine> History() { lock (history) return new List<ChatLine>(history); }

        // start / stop listening when the settings change
        public void Apply(Config c)
        {
            cfg = c;
            Speech.MinConfidence = (float)c.SpeechMinConfidence;   // applies live
            string sig = c.ChatListen ? c.ChatEngine + "|" + c.ChatLanguage + "|" + c.ChatMic + "|" + c.SpeechAutoGain + "|" + string.Join("¦", c.SpeechPhrases.ToArray()) : "off";
            if (sig == runningSig) return;
            Speech.Phrases = new List<string>(c.SpeechPhrases); Speech.AutoGain = c.SpeechAutoGain;
            runningSig = sig;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { if (c.ChatListen) Speech.Start(c.ChatEngine, c.ChatLanguage, c.ChatMic); else Speech.Stop(); }
                catch (Exception e) { Speech.Status = "Speech failed: " + e.Message; }
                OscStats.Engine.Log("Speech to text: " + Speech.Status + ".");
            });
        }

        // something you said (or typed): translate if wanted, then to the chatbox
        public void Said(string text, bool typed)
        {
            Config c = cfg;
            if (c == null || string.IsNullOrEmpty(text)) return;
            ChatLine line = new ChatLine { Time = DateTime.Now, Text = text, Typed = typed };
            lock (history) { history.Add(line); while (history.Count > 100) history.RemoveAt(0); }
            Version++;
            ThreadPool.QueueUserWorkItem(delegate
            {
                if (c.Translate)
                {
                    string err;
                    line.Translation = Translator.Translate(c.TransProvider, c.TransKey, c.TransServer, text, c.TransFrom, c.TransTo, out err);
                    line.Error = err;
                    TranslateStatus = err == null ? "Translated with " + ProviderName(c.TransProvider) : "Couldn't translate: " + err;
                    Version++;
                }
                if (!typed && !c.ChatToChatbox) return;
                string tr = line.Translation;
                string outText = !c.Translate || string.IsNullOrEmpty(tr) ? text
                    : c.ChatOutput == "translation" ? tr
                    : c.ChatOutput == "original" ? text
                    : text + "\n" + "🌐 " + tr;
                pendingSay = outText;
            });
        }

        static string ProviderName(string p) { foreach (string[] x in Translator.Providers) if (x[0] == p) return x[1].Split(' ')[0]; return p; }

        public string TakePending() { string s = pendingSay; pendingSay = null; return s; }

        // ---- status messages: take turns as {status}
        int statusOffset;
        public void NextStatus() { statusOffset++; Version++; }
        public string CurrentStatus(Config c)
        {
            if (!c.StatusOn) return null;
            List<string> msgs = c.StatusMessages.FindAll(m => m.Trim().Length > 0);
            if (msgs.Count == 0) return null;
            long slot = (long)(DateTime.Now - DateTime.Today).TotalSeconds / Math.Max(1, c.StatusSeconds);
            return msgs[(int)((slot + statusOffset) % msgs.Count)];
        }
    }
}
