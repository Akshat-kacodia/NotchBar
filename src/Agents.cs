using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NotchBar
{
    // Claude Code permission requests, answered from the bar. NotchBarHook.exe brings each one here.
    partial class Bar
    {
        class AgentAsk
        {
            public string Headline, Detail, Extra, Folder;
            public readonly TaskCompletionSource<string> Done = new TaskCompletionSource<string>();
        }

        const int AgentWaitSeconds = 180;      // then the terminal asks instead
        readonly List<AgentAsk> asks = new List<AgentAsk>();
        TcpListener agentListener;
        string agentToken, agentNote;

        static string AgentFile { get { return Path.Combine(Log.Dir, "agent.txt"); } }
        static string HookExe { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "NotchBarHook.exe"); } }
        static string ClaudeSettings { get { return Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude"), "settings.json"); } }

        bool AgentWaiting { get { return tab == "agent" && asks.Count > 0; } }

        void StartAgents()
        {
            try
            {
                var bytes = new byte[24];
                using (var rng = new RNGCryptoServiceProvider()) rng.GetBytes(bytes);
                agentToken = string.Concat(bytes.Select(b => b.ToString("x2")));
                // Only this computer can connect, and only with the secret in the data folder.
                agentListener = new TcpListener(IPAddress.Loopback, 0);
                agentListener.Start();
                File.WriteAllBytes(AgentFile, Vault.Lock(Encoding.ASCII.GetBytes(((IPEndPoint)agentListener.LocalEndpoint).Port + " " + agentToken)));
                var t = new Thread(AcceptAgents);
                t.IsBackground = true;
                t.Start();
            }
            catch (Exception ex) { Log.Error("agent start", ex); }
        }

        void StopAgents()
        {
            try { if (agentListener != null) agentListener.Stop(); File.Delete(AgentFile); } catch { }
            foreach (var a in asks) a.Done.TrySetResult(null);
            asks.Clear();
        }

        void AcceptAgents()
        {
            while (true)
            {
                TcpClient c;
                try { c = agentListener.AcceptTcpClient(); } catch { return; }
                ThreadPool.QueueUserWorkItem(o => ServeAgent(c));
            }
        }

        void ServeAgent(TcpClient c)
        {
            using (c)
            {
                try
                {
                    c.ReceiveTimeout = 5000;
                    var net = c.GetStream();
                    // "NOTCHBAR1 <secret> <length>" on one line, then the request itself.
                    var line = new List<byte>();
                    int b;
                    while ((b = net.ReadByte()) >= 0 && b != '\n') { line.Add((byte)b); if (line.Count > 200) return; }
                    var head = Encoding.ASCII.GetString(line.ToArray()).Split(' ');
                    int length;
                    if (head.Length != 3 || head[0] != "NOTCHBAR1" || head[1] != agentToken || !int.TryParse(head[2], out length) || length < 0 || length > 4 << 20) return;
                    var data = new byte[length];
                    for (int got = 0, n; got < length; got += n)
                        if ((n = net.Read(data, got, length - got)) <= 0) return;
                    var req = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(Encoding.UTF8.GetString(data)) as Dictionary<string, object>;
                    if (req == null || Str(req, "hook_event_name") != "PermissionRequest") return;
                    var ask = Describe(req);
                    Dispatcher.BeginInvoke(new Action(() => AddAsk(ask)));
                    var until = DateTime.UtcNow.AddSeconds(AgentWaitSeconds);
                    while (!ask.Done.Task.Wait(500))
                    {
                        // Claude Code gave up on the hook, for example after Esc.
                        bool gone = c.Client.Poll(0, SelectMode.SelectRead) && c.Client.Available == 0;
                        if (gone || DateTime.UtcNow > until) { ask.Done.TrySetResult(null); break; }
                    }
                    Dispatcher.BeginInvoke(new Action(() => DropAsk(ask)));
                    string answer = ask.Done.Task.Result;
                    if (answer == null) return;
                    // The first line repeats the secret, so the helper knows the answer really comes from NotchBar.
                    var reply = Encoding.UTF8.GetBytes("NOTCHBAR1 " + agentToken + "\n" + answer);
                    net.Write(reply, 0, reply.Length);
                }
                catch (Exception ex) { Log.Error("agent", ex); }
            }
        }

        static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) && v != null ? v.ToString() : "";
        }

        static AgentAsk Describe(Dictionary<string, object> req)
        {
            var a = new AgentAsk();
            string tool = Str(req, "tool_name");
            object raw;
            req.TryGetValue("tool_input", out raw);
            var input = raw as Dictionary<string, object>;
            a.Folder = Path.GetFileName(Str(req, "cwd").TrimEnd('\\', '/'));
            switch (tool)
            {
                case "Bash":
                case "PowerShell":
                    a.Headline = "Run a command"; a.Detail = Str(input, "command"); a.Extra = Str(input, "description"); break;
                case "Edit":
                case "MultiEdit":
                    a.Headline = "Edit a file"; a.Detail = Str(input, "file_path"); break;
                case "Write":
                    a.Headline = "Write a file"; a.Detail = Str(input, "file_path"); break;
                case "NotebookEdit":
                    a.Headline = "Edit a notebook"; a.Detail = Str(input, "notebook_path"); break;
                case "Read":
                    a.Headline = "Read a file"; a.Detail = Str(input, "file_path"); break;
                case "WebFetch":
                    a.Headline = "Open a web page"; a.Detail = Str(input, "url"); a.Extra = Str(input, "prompt"); break;
                case "WebSearch":
                    a.Headline = "Search the web"; a.Detail = Str(input, "query"); break;
                default:
                    var parts = tool.Split(new[] { "__" }, StringSplitOptions.None);
                    a.Headline = parts.Length == 3 && parts[0] == "mcp" ? "Use " + parts[2] + " from " + parts[1] : "Use " + (tool.Length > 0 ? tool : "a tool");
                    a.Detail = input == null ? "" : new JavaScriptSerializer().Serialize(input);
                    break;
            }
            if (string.IsNullOrWhiteSpace(a.Detail) && input != null) a.Detail = new JavaScriptSerializer().Serialize(input);
            if (a.Detail.Length > 4000) a.Detail = a.Detail.Substring(0, 4000) + " …";
            if (a.Extra != null && a.Extra.Length > 300) a.Extra = a.Extra.Substring(0, 300) + "…";
            return a;
        }

        void AddAsk(AgentAsk ask)
        {
            if (ask.Done.Task.IsCompleted) return;
            asks.Add(ask);
            pages["agent"] = null;
            if (asks.Count == 1) System.Media.SystemSounds.Asterisk.Play();
            if (Notice != null && Native.FullscreenApp(Native.Monitor(CentreOf(monitor)))) Notice("Claude Code is waiting", ask.Headline);
            OpenFor(0, "agent");
        }

        void DropAsk(AgentAsk ask)
        {
            if (!asks.Remove(ask)) return;
            pages["agent"] = null;
            if (tab != "agent") return;
            if (asks.Count > 0) Show("agent"); else CloseBar();
        }

        void Answer(AgentAsk ask, string behavior)
        {
            string json = behavior == null ? null :
                "{\"hookSpecificOutput\":{\"hookEventName\":\"PermissionRequest\",\"decision\":{\"behavior\":\"" + behavior + "\"" +
                (behavior == "deny" ? ",\"message\":\"The user denied this from NotchBar.\"" : "") + "}}}";
            ask.Done.TrySetResult(json);
            DropAsk(ask);
        }

        FrameworkElement BuildAgent()
        {
            if (asks.Count == 0) return BuildAgentSetup();
            var ask = asks[0];
            var mono = new FontFamily("Cascadia Mono, Consolas");
            var detail = Ui.Text(ask.Detail, 12, Ui.White, false);
            detail.FontFamily = mono; detail.TextWrapping = TextWrapping.Wrap; detail.TextTrimming = TextTrimming.None;
            var box = new Border();
            box.Background = Ui.CardHi; box.CornerRadius = new CornerRadius(10); box.Padding = new Thickness(10, 7, 10, 7);
            box.Child = Ui.Scroll(detail, false);

            var head = Ui.Row(Ui.Text(ask.Headline, 16, Ui.White, true), Ui.Text("   Claude Code" + (ask.Folder.Length > 0 ? " · " + ask.Folder : ""), 12, Ui.Dim, false));
            var extra = Ui.Text(ask.Extra ?? "", 12, Ui.Dim, false);
            extra.Visibility = string.IsNullOrEmpty(ask.Extra) ? Visibility.Collapsed : Visibility.Visible;
            var more = Ui.Text(asks.Count > 1 ? (asks.Count - 1) + " more waiting" : "", 12, Ui.Amber, true);

            var allow = Ui.Button(Ui.Text("Allow", 13, Ui.Panel, true), 14, Ui.White, "Allow this once", () => Answer(ask, "allow"));
            allow.Padding = new Thickness(18, 5, 18, 6);
            var deny = Ui.Button(Ui.Text("Deny", 13, Ui.Red, true), 14, Ui.CardHi, "Deny and tell Claude", () => Answer(ask, "deny"));
            deny.Padding = new Thickness(16, 5, 16, 6);
            var later = Ui.TextButton("Answer in terminal", "Show the usual prompt in the terminal", () => Answer(ask, null));
            var buttons = Ui.Row(later.M(0, 0, 8, 0), deny.M(0, 0, 8, 0), allow);
            buttons.HorizontalAlignment = HorizontalAlignment.Right;

            var page = Ui.Rows("Auto", "*", "Auto", "Auto")
                .Add(head.M(0, 0, 0, 8))
                .Add(box.At(1, 0))
                .Add(extra.M(2, 6, 0, 0).At(2, 0))
                .Add(Ui.Columns("*", "Auto").Add(more).Add(buttons.At(0, 1)).M(0, 10, 0, 0).At(3, 0));
            return Ui.MakeCard(page, 14);
        }

        FrameworkElement BuildAgentSetup()
        {
            bool on = ClaudeConnected();
            var status = Ui.Text(on ? "Connected. Requests appear here in new Claude Code sessions." : "Not connected", 12, on ? Ui.Green : Ui.Dim, true);
            var about = Ui.Text("When Claude Code needs permission to run a command or change a file, the bar drops down so you can allow or deny it without going back to the terminal. If NotchBar is closed or you don't answer within 3 minutes, the terminal asks as usual. There is no \"always allow\" here, on purpose.", 12, Ui.Dim, false);
            about.TextWrapping = TextWrapping.Wrap; about.TextTrimming = TextTrimming.None;
            var note = Ui.Text(agentNote ?? "", 12, Ui.Amber, false);
            note.TextWrapping = TextWrapping.Wrap;
            var button = Ui.TextButton(on ? "Disconnect" : "Connect Claude Code", null, () =>
            {
                agentNote = SetClaudeHook(!on);
                pages["agent"] = null;
                Show("agent");
                agentNote = null;
            });
            var col = Ui.Col(Ui.Text("Approve Claude Code from the notch", 16, Ui.White, true), about.M(0, 6, 0, 10),
                Ui.Columns("*", "Auto").Add(status).Add(button.At(0, 1)), note.M(0, 6, 0, 0));
            return Ui.MakeCard(col, 14);
        }

        // Run by the uninstaller: takes NotchBar out of Claude Code and out of Windows startup.
        internal static void CleanUp()
        {
            try { if (ClaudeConnected()) SetClaudeHook(false); } catch { }
            try { Settings.RunAtStartup = false; } catch { }
        }

        static bool ClaudeConnected()
        {
            try { return File.Exists(ClaudeSettings) && File.ReadAllText(ClaudeSettings).Contains("NotchBarHook"); } catch { return false; }
        }

        // Adds or removes NotchBar's hook in Claude Code's own settings, keeping everything else.
        static string SetClaudeHook(bool on)
        {
            try
            {
                if (on && !File.Exists(HookExe)) return "NotchBarHook.exe is missing. Run build.bat again.";
                var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                string file = ClaudeSettings;
                Dictionary<string, object> root = new Dictionary<string, object>();
                if (File.Exists(file))
                {
                    string text = File.ReadAllText(file);
                    if (text.Trim().Length > 0)
                    {
                        try { root = js.DeserializeObject(text) as Dictionary<string, object>; } catch { root = null; }
                        if (root == null) return "Claude Code's settings.json could not be read, so it was left alone.";
                    }
                    string backup = file + ".before-notchbar";
                    if (!File.Exists(backup)) File.Copy(file, backup);
                }
                else Directory.CreateDirectory(Path.GetDirectoryName(file));

                object h;
                var hooks = root.TryGetValue("hooks", out h) && h is Dictionary<string, object> ? (Dictionary<string, object>)h : new Dictionary<string, object>();
                object l;
                var list = hooks.TryGetValue("PermissionRequest", out l) && l is object[] ? ((object[])l).ToList() : new List<object>();
                list.RemoveAll(e => js.Serialize(e).Contains("NotchBarHook"));
                if (on)
                {
                    var handler = new Dictionary<string, object>();
                    handler["type"] = "command";
                    handler["command"] = "\"" + HookExe.Replace('\\', '/') + "\"";
                    handler["timeout"] = AgentWaitSeconds + 30;
                    var entry = new Dictionary<string, object>();
                    entry["hooks"] = new object[] { handler };
                    list.Add(entry);
                }
                if (list.Count > 0) hooks["PermissionRequest"] = list.ToArray(); else hooks.Remove("PermissionRequest");
                if (hooks.Count > 0) root["hooks"] = hooks; else root.Remove("hooks");
                File.WriteAllText(file, Pretty(js.Serialize(root)) + "\n", new UTF8Encoding(false));
                return null;
            }
            catch (Exception ex) { Log.Error("claude settings", ex); return "Could not change Claude Code's settings: " + ex.Message; }
        }

        static string Pretty(string json)
        {
            var sb = new StringBuilder();
            int depth = 0;
            bool inText = false;
            Action line = () => { sb.Append('\n'); sb.Append(' ', depth * 2); };
            for (int i = 0; i < json.Length; i++)
            {
                char ch = json[i];
                if (inText)
                {
                    sb.Append(ch);
                    if (ch == '\\' && i + 1 < json.Length) sb.Append(json[++i]);
                    else if (ch == '"') inText = false;
                    continue;
                }
                switch (ch)
                {
                    case '"': inText = true; sb.Append(ch); break;
                    case '{':
                    case '[':
                        sb.Append(ch);
                        if (i + 1 < json.Length && (json[i + 1] == '}' || json[i + 1] == ']')) sb.Append(json[++i]);
                        else { depth++; line(); }
                        break;
                    case '}':
                    case ']': depth--; line(); sb.Append(ch); break;
                    case ',': sb.Append(ch); line(); break;
                    case ':': sb.Append(": "); break;
                    default: sb.Append(ch); break;
                }
            }
            return sb.ToString();
        }
    }
}
