global using System.Diagnostics;
global using static System.IO.Path;
global using System.Runtime.InteropServices;
global using System.Text.Json;
global using System.Text.Json.Nodes;
global using static U;
using System.Drawing.Drawing2D;
using System.Text;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;
using NAudio.CoreAudioApi;

static class U
{
    public static string Base = AppContext.BaseDirectory,
        Root = GetFullPath(Combine(Base, "..")),
        Data = Combine(Root, "Data"),
        Ui = Combine(Base, "ui");
    public static bool test;

    public static string V(this JsonNode n, string k, string v = "") => n?[k]?.ToString() ?? v;

    public static int I(this JsonNode n, string k, int v = 0) =>
        int.TryParse(n.V(k), out var x) ? x : v;

    public static double D(this JsonNode n, string k, double v = 0) =>
        double.TryParse(n.V(k), System.Globalization.CultureInfo.InvariantCulture, out var x)
            ? x
            : v;

    public static bool B(this JsonNode n, string k) =>
        n.V(k).Equals("true", StringComparison.OrdinalIgnoreCase);

    public static string Id() => Guid.NewGuid().ToString("N");

    public static JsonNode Node(object obj) => JsonSerializer.SerializeToNode(obj);

    public static void Merge(JsonNode dst, JsonNode patch)
    {
        foreach (var p in patch.AsObject())
            if (p.Value is JsonObject && dst[p.Key] is JsonObject)
                Merge(dst[p.Key], p.Value);
            else
                dst[p.Key] = p.Value?.DeepClone();
    }

    public static JsonNode Read(string p) => JsonNode.Parse(File.ReadAllText(p));

    public static void Write(string p, JsonNode j)
    {
        File.WriteAllText(p + ".tmp", j.ToJsonString());
        File.Move(p + ".tmp", p, true);
    }

    public static void Log(object o)
    {
        try
        {
            File.AppendAllText(
                Combine(Data, "Cuecast.log"),
                DateTime.Now + " " + o + Environment.NewLine
            );
        }
        catch { }
    }

    public static void Open(string p) =>
        Process.Start(new ProcessStartInfo(p) { UseShellExecute = true });

    public static void Reveal(string p) =>
        Process.Start(
            new ProcessStartInfo("explorer.exe", "/select,\"" + p.Replace('/', '\\') + "\"")
            {
                UseShellExecute = true,
            }
        );

    public static string Slash(string s) => s.Replace('\\', '/');

    [DllImport("user32.dll")]
    public static extern bool SetWindowDisplayAffinity(nint h, int flags);

    [DllImport("user32.dll")]
    public static extern bool GetWindowDisplayAffinity(nint h, out int flags);

    [DllImport("user32.dll")]
    public static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    public static extern nint PostMessage(nint h, int m, nint w, nint l);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(nint h);

    [DllImport("user32.dll")]
    public static extern bool IsIconic(nint h);

    [DllImport("user32.dll")]
    public static extern bool IsWindow(nint h);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(nint h, out Rect r);

    [DllImport("user32.dll")]
    public static extern nint MonitorFromPoint(Point p, int flags);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(nint h, out int pid);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowText(nint h, StringBuilder s, int n);

    [DllImport("user32.dll")]
    public static extern bool PrintWindow(nint h, nint dc, int flags);

    public delegate bool Each(nint h, nint p);

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(Each cb, nint p);

    [DllImport("user32.dll")]
    public static extern bool RegisterHotKey(nint h, int id, uint mods, uint key);

    [DllImport("user32.dll")]
    public static extern bool UnregisterHotKey(nint h, int id);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern nint FindWindowEx(nint h, nint after, string c, string name);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(nint h, int x);

    [DllImport("dwmapi.dll")]
    public static extern int DwmGetWindowAttribute(nint h, int attr, out int v, int bytes);

    public struct Rect
    {
        public int l,
            t,
            r,
            b;
        public Rectangle Box => Rectangle.FromLTRB(l, t, r, b);
    }

    public static Rectangle Box(nint h)
    {
        GetWindowRect(h, out var r);
        return r.Box;
    }

    public static string Picture(Bitmap b, int max)
    {
        int w = Math.Min(max, b.Width);
        using var thumb = new Bitmap(b, w, Math.Max(1, w * b.Height / b.Width));
        using var ms = new MemoryStream();
        thumb.Save(ms, System.Drawing.Imaging.ImageFormat.Jpeg);
        return "data:image/jpeg;base64," + Convert.ToBase64String(ms.ToArray());
    }
}

class Page : Form
{
    public WebView2 web = new() { Dock = DockStyle.Fill };
    public string role;
    public Host host;
    public bool Protected => GetWindowDisplayAffinity(Handle, out int v) && v == 17;

    public Page(string name = "index")
    {
        role = name;
        Text = "Cuecast • " + (name == "index" ? "Windows" : name);
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath);
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(248, 247, 253);
        if (name != "index")
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.FromArgb(26, 24, 34);
            web.DefaultBackgroundColor = Color.Transparent;
        }
        Controls.Add(web);
    }

    public void Shape()
    {
        if (role == "index" || role == "area" || Width < 40 || Height < 40)
            return;
        using var p = new GraphicsPath();
        int d =
            role == "hud" ? Height - 2
            : role == "camera" ? 46
            : 26;
        if (role == "camera" && host.s.V("camera_shape") == "circle" || role == "countdown")
            p.AddEllipse(ClientRectangle);
        else
        {
            p.AddArc(0, 0, d, d, 180, 90);
            p.AddArc(Width - d, 0, d, d, 270, 90);
            p.AddArc(Width - d, Height - d, d, d, 0, 90);
            p.AddArc(0, Height - d, d, d, 90, 90);
            p.CloseFigure();
        }
        var old = Region;
        Region = new Region(p);
        old?.Dispose();
    }

    public async Task LoadPage(string query = "")
    {
        _ = Handle;
        Shape();
        SizeChanged += (a, b) => Shape();
        if (role == "prompter")
            Opacity = Math.Clamp(host.s["prompter"].D("opacity", .86), .15, 1);
        if (role != "camera" && role != "index" && !SetWindowDisplayAffinity(Handle, 17))
            throw new Exception("Windows could not exclude the " + role + " overlay from capture.");
        await web.EnsureCoreWebView2Async(host.env);
        void FitPage()
        {
            double scale = DeviceDpi / 96d;
            int min = role switch
            {
                "index" => 1090,
                "hud" => 560,
                "camera" => 170,
                "prompter" => 455,
                "countdown" => 164,
                _ => 0,
            };
            if (min > 0)
                web.ZoomFactor = Math.Clamp(ClientSize.Width / (scale * min), .5, 1);
        }
        FitPage();
        SizeChanged += (a, b) => FitPage();
        DpiChanged += (a, b) => FitPage();
        var core = web.CoreWebView2;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.SetVirtualHostNameToFolderMapping(
            "cuecast.local",
            Ui,
            CoreWebView2HostResourceAccessKind.Deny
        );
        string uri = "https://cuecast.local/" + role + ".html" + query;
        core.NavigationStarting += (a, e) =>
        {
            if (e.Uri != uri)
                e.Cancel = true;
        };
        core.NewWindowRequested += (a, e) => e.Handled = true;
        core.PermissionRequested += (a, e) =>
        {
            e.State =
                e.Uri.StartsWith("https://cuecast.local/")
                && (
                    (role == "camera" && e.PermissionKind == CoreWebView2PermissionKind.Camera)
                    || (
                        role == "index" && e.PermissionKind == CoreWebView2PermissionKind.Microphone
                    )
                )
                    ? CoreWebView2PermissionState.Allow
                    : CoreWebView2PermissionState.Deny;
        };
        await core.AddScriptToExecuteOnDocumentCreatedAsync(
            File.ReadAllText(Combine(Ui, "bridge.js"))
        );
        core.WebMessageReceived += (sender, e) =>
        {
            if (e.Source != uri)
                return;
            var m = JsonNode.Parse(e.WebMessageAsJson);
            BeginInvoke(async () =>
            {
                if (IsDisposed)
                    return;
                try
                {
                    object result = await host.Command(this, m.V("cmd"), m["args"]);
                    Send(new { id = m.I("id"), result });
                }
                catch (Exception ex)
                {
                    Log(m.V("cmd") + " " + ex.Message);
                    Send(new { id = m.I("id"), error = ex.Message });
                }
            });
        };
        var ready = new TaskCompletionSource();
        core.NavigationCompleted += (a, e) =>
        {
            if (e.IsSuccess)
                ready.TrySetResult();
            else
                ready.TrySetException(new Exception(e.WebErrorStatus.ToString()));
        };
        core.Navigate(uri);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(12));
    }

    public void Send(object x)
    {
        if (!IsDisposed && web.CoreWebView2 != null)
            web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(x));
    }
}

partial class Host : Page
{
    public CoreWebView2Environment env;
    public JsonNode s;
    string config = Combine(Data, "settings.json");
    Dictionary<string, Page> pages = new();
    List<string> notices = new();
    NotifyIcon tray;
    string state = "idle";
    bool closing;

    public Host()
    {
        host = this;
        pages[role] = this;
        var b = Screen.PrimaryScreen.WorkingArea;
        Size = new Size(Math.Min(1230, b.Width), Math.Min(845, b.Height));
        MinimumSize = new Size(Math.Min(920, b.Width), Math.Min(590, b.Height));
        Location = new Point(b.Left + (b.Width - Width) / 2, b.Top + (b.Height - Height) / 2);
        s = Node(
            new
            {
                output_dir = Combine(Root, "Recordings"),
                format = "mp4",
                quality = "custom",
                resolution = "1080",
                codec = "h264",
                fps = 30,
                show_cursor = true,
                show_clicks = false,
                countdown = 3,
                hide_icons = false,
                system_audio = true,
                system_volume = 100,
                mic_volume = 100,
                mic_id = "",
                camera_enabled = false,
                camera_id = "",
                camera_shape = "circle",
                camera_size = 220,
                camera_mirror = true,
                mode = "display",
                prompter = new
                {
                    text = "أهلًا بيكم في الدرس!\n\nاكتب النص هنا واقرأه أثناء التسجيل.\n\nاضغط على المسافة للتشغيل أو الإيقاف المؤقت، واستخدم الأسهم لتغيير السرعة.",
                    font_size = 34,
                    speed = 30,
                    width = 640,
                    height = 260,
                    opacity = .86,
                    mirror = false,
                    auto_start = true,
                    line_height = 1.5,
                    align = "center",
                    guide = true,
                },
                keys = new
                {
                    record = "Ctrl+Shift+Digit9",
                    pause = "Ctrl+Shift+Digit8",
                    prompter = "Ctrl+Shift+Digit0",
                },
            }
        );
        if (File.Exists(config))
            Merge(s, Read(config));
        s["camera_enabled"] = false;
        Directory.CreateDirectory(Output);
        Shown += async (o, e) =>
        {
            try
            {
                if (!test)
                {
                    Icons(false);
                    InitTray();
                    KeysOn(true);
                    SystemEvents.SessionSwitch += Lock;
                    SystemEvents.PowerModeChanged += Power;
                }
                LoadCourses();
                env = await CoreWebView2Environment.CreateAsync(
                    null,
                    Combine(Data, "WebView2"),
                    new CoreWebView2EnvironmentOptions(
                        "--disable-background-timer-throttling --disable-renderer-backgrounding"
                    )
                );
                await LoadPage();
                if (test)
                {
                    await Smoke();
                    return;
                }
                await Recover();
            }
            catch (Exception ex)
            {
                Log(ex);
                Environment.ExitCode = 1;
                if (!test)
                    MessageBox.Show(ex.Message, "Cuecast");
                closing = true;
                Close();
            }
        };
        FormClosing += async (o, e) =>
        {
            if (closing)
                return;
            if (state != "idle")
            {
                e.Cancel = true;
                quitAfter = true;
                await Stop();
                return;
            }
            if (jobs.Count > 0 || lessons.Count > 0)
            {
                e.Cancel = true;
                MessageBox.Show(
                    "Please finish or cancel the current exports and uploads first.",
                    "Cuecast"
                );
                return;
            }
            closing = true;
            KeysOn(false);
            if (tray != null)
                tray.Dispose();
            SystemEvents.SessionSwitch -= Lock;
            SystemEvents.PowerModeChanged -= Power;
            foreach (var f in pages.Values.Where(p => p != this).ToArray())
                f.Close();
        };
    }

    string Output => s.V("output_dir");

    void Surface()
    {
        Show();
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        Activate();
    }

    public void Emit(string name, object data = null)
    {
        foreach (var f in pages.Values.ToArray())
            f.Send(new { @event = name, payload = data });
    }

    Page P(string key) => pages.GetValueOrDefault(key);

    void Dismiss(string key) => P(key)?.Close();

    void InitTray()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(
            "Show Cuecast",
            null,
            (a, b) =>
            {
                if (state == "idle")
                    Surface();
                else
                    P("hud")?.Activate();
            }
        );
        menu.Items.Add("Start / stop", null, async (a, b) => await RecordKey());
        menu.Items.Add("Pause / resume", null, async (a, b) => await Pause());
        menu.Items.Add(
            "Teleprompter",
            null,
            async (a, b) => await Command(this, "toggle_prompter", new JsonObject())
        );
        menu.Items.Add("Exit", null, (a, b) => Close());
        tray = new NotifyIcon
        {
            Text = "Cuecast for Windows",
            Icon = Icon,
            Visible = true,
            ContextMenuStrip = menu,
        };
        tray.DoubleClick += (a, b) =>
        {
            if (state == "idle")
                Surface();
            else
                P("hud")?.Activate();
        };
    }

    async Task<Page> Popup(string key, Rectangle bounds, string query = "")
    {
        if (P(key) != null)
            return P(key);
        var f = new Page(key) { host = this, Bounds = bounds };
        pages[key] = f;
        if (key == "prompter")
            f.MinimumSize = new Size(410, 170);
        f.FormClosing += (a, e) =>
        {
            if (key == "hud" && state is "recording" or "paused" or "starting")
            {
                e.Cancel = true;
                BeginInvoke(async () => await Stop());
            }
        };
        f.FormClosed += (a, e) =>
        {
            pages.Remove(key);
            if (key == "prompter")
                Emit("prompter-visibility", false);
            if (key == "area" && !closing)
                Surface();
            if (key == "camera" && s.B("camera_enabled") && !closing)
            {
                s["camera_enabled"] = false;
                Emit(
                    "settings-changed",
                    new { settings = s, patch = new { camera_enabled = false } }
                );
            }
        };
        try
        {
            await f.LoadPage(query);
            if (f.IsDisposed)
                return null;
            f.Show();
            if (key == "prompter")
                Emit("prompter-visibility", true);
            return f;
        }
        catch
        {
            f.Dispose();
            pages.Remove(key);
            throw;
        }
    }

    Rectangle Work => Screen.FromControl(this).WorkingArea;

    Rectangle CameraRect()
    {
        int w = Math.Clamp(s.I("camera_size"), 140, 420),
            h = s.V("camera_shape") == "wide" ? w * 9 / 16 : w;
        var loc = P("camera")?.Location ?? new Point(Work.Right - w - 36, Work.Bottom - h - 90);
        return new Rectangle(loc, new Size(w, h));
    }

    async Task Prompt()
    {
        int w = Math.Min(Work.Width, s["prompter"].I("width", 640));
        await Popup(
            "prompter",
            new Rectangle(
                Work.X + (Work.Width - w) / 2,
                Work.Y + 28,
                w,
                Math.Min(Work.Height, s["prompter"].I("height", 260))
            )
        );
    }

    object Devices()
    {
        using var en = new MMDeviceEnumerator();
        var m = en.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active)
            .Select(d => new
            {
                id = d.ID,
                name = d.FriendlyName,
                bluetooth = d.FriendlyName.Contains("Bluetooth"),
            })
            .ToArray();
        using var k = Registry.ClassesRoot.OpenSubKey(
            @"CLSID\{860BB310-5D01-11d0-BD3B-00A0C911CE86}\Instance"
        );
        var cams = new List<object>();
        foreach (var key in k?.GetSubKeyNames() ?? [])
        {
            using var c = k.OpenSubKey(key);
            if (c.GetValue("FriendlyName") is string n)
                cams.Add(new { id = n, name = n });
        }
        if (cams.Count == 0)
            cams.Add(new { id = "", name = "Default camera" });
        return new { microphones = m, cameras = cams };
    }

    Dictionary<long, int> eligible = new();

    object Sources()
    {
        var displays = Screen
            .AllScreens.Select(
                (d, i) =>
                    new
                    {
                        id = i + 1,
                        name = "Display " + (i + 1),
                        width = d.Bounds.Width,
                        height = d.Bounds.Height,
                        pixel_width = d.Bounds.Width,
                        pixel_height = d.Bounds.Height,
                        is_main = d.Primary,
                    }
            )
            .ToList();
        List<object> windows = new();
        eligible.Clear();
        EnumWindows(
            (h, _) =>
            {
                if (!IsWindowVisible(h) || IsIconic(h))
                    return true;
                GetWindowThreadProcessId(h, out int pid);
                if (pid == Environment.ProcessId)
                    return true;
                var title = new StringBuilder(512);
                var box = Box(h);
                if (
                    GetWindowText(h, title, 512) == 0
                    || box.Width < 100
                    || box.Height < 60
                    || title.ToString() == "Program Manager"
                )
                    return true;
                DwmGetWindowAttribute(h, 14, out int cloak, 4);
                if (cloak != 0)
                    return true;
                try
                {
                    using var p = Process.GetProcessById(pid);
                    windows.Add(
                        new
                        {
                            id = (long)h,
                            app = p.ProcessName,
                            title = title.ToString(),
                            width = box.Width,
                            height = box.Height,
                        }
                    );
                    eligible[(long)h] = pid;
                }
                catch { }
                return true;
            },
            0
        );
        return new { displays, windows };
    }

    Screen Display(int id) => Screen.AllScreens.ElementAtOrDefault(id - 1) ?? Screen.PrimaryScreen;

    static string Thumb(bool display, int id, int width)
    {
        var b = display ? Screen.AllScreens[id - 1].Bounds : Box(id);
        if (b.Width < 1 || b.Height < 1 || b.Width * b.Height > 40000000)
            return null;
        using var bitmap = new Bitmap(b.Width, b.Height);
        using (var g = Graphics.FromImage(bitmap))
        {
            if (display)
                g.CopyFromScreen(b.Location, Point.Empty, b.Size);
            else
            {
                var h = g.GetHdc();
                try
                {
                    if (!PrintWindow(id, h, 2))
                        return null;
                }
                finally
                {
                    g.ReleaseHdc(h);
                }
            }
        }
        return Picture(bitmap, width);
    }

    public async Task<object> Command(Page f, string cmd, JsonNode a)
    {
        switch (cmd)
        {
            case "get_settings":
                return s;
            case "set_settings":
                var patch = a["patch"];
                Merge(s, patch);
                if (patch["prompter"]?["opacity"] != null && P("prompter") is Page prompt)
                {
                    prompt.Opacity = Math.Clamp(s["prompter"].D("opacity", .86), .15, 1);
                    if (!prompt.Protected && !SetWindowDisplayAffinity(prompt.Handle, 17))
                    {
                        prompt.Close();
                        throw new Exception("Unable to keep the script private.");
                    }
                }
                Write(config, s);
                Emit("settings-changed", new { settings = s, patch });
                return s;
            case "get_permissions":
                return new
                {
                    screen = true,
                    microphone = "windows",
                    camera = "windows",
                };
            case "open_privacy_settings":
                Open(
                    a.V("kind") == "camera"
                        ? "ms-settings:privacy-webcam"
                        : "ms-settings:privacy-microphone"
                );
                break;
            case "updates_enabled":
                return false;
            case "take_pending_open":
            case "debug_ui":
            case "return_focus":
                break;
            case "take_notices":
                var notes = notices.ToArray();
                notices.Clear();
                return notes;
            case "list_devices":
                return Devices();
            case "list_sources":
                return test ? FakeSources() : Sources();
            case "thumbnail":
                if (test)
                    return null;
                return await Task.Run(() =>
                    Thumb(a.V("kind") == "display", a.I("id"), a.I("maxWidth", 320))
                );
            case "show_main_window":
                Surface();
                break;
            case "log":
                Log(f.role + " " + a.V("text"));
                break;
            case "open_camera":
                await Popup("camera", CameraRect());
                break;
            case "resize_camera":
                if (P("camera") is Page c)
                {
                    c.Bounds = CameraRect();
                    c.Shape();
                }
                break;
            case "close_camera":
                Dismiss("camera");
                break;
            case "toggle_prompter":
            case "open_prompter":
            case "close_prompter":
                if (cmd == "close_prompter" || cmd == "toggle_prompter" && P("prompter") != null)
                    Dismiss("prompter");
                else
                    await Prompt();
                break;
            case "prompter_control":
                Emit("prompter-control", a.V("action"));
                break;
            case "emit":
                if (f.role == "prompter" && a.V("event") is "prompter-status" or "prompter-ready")
                    Emit(a.V("event"), a["payload"]);
                break;
            case "drag":
            case "resize":
                ReleaseCapture();
                PostMessage(f.Handle, 0xA1, cmd == "drag" ? 2 : 17, 0);
                break;
            case "select_area":
            {
                var id = a.I("displayId", 1);
                var b = Display(id).Bounds;
                Hide();
                await Task.Delay(220);
                try
                {
                    var bg = await Task.Run(() => Thumb(true, id, b.Width));
                    var area = await Popup("area", b, "?display=" + id);
                    await area.web.ExecuteScriptAsync(
                        "document.body.style.background='url("
                            + bg
                            + ") center/100% 100% no-repeat'"
                    );
                }
                catch
                {
                    Surface();
                    throw;
                }
                break;
            }
            case "finish_area":
                if (a["area"] is JsonNode ar)
                {
                    var scale = f.DeviceDpi / 96.0;
                    foreach (var k in new[] { "x", "y", "width", "height" })
                        ar[k] = (int)Math.Round(ar.D(k) * scale);
                    Emit("area-selected", ar);
                }
                Dismiss("area");
                break;
            case "get_shortcuts":
                return KeyList();
            case "set_shortcut":
                return SetKey(a);
            case "suspend_shortcuts":
                KeysOn(!a.B("on"));
                break;
            case "start_recording":
                await Start(a["args"]);
                break;
            case "recording_status":
                return new
                {
                    state,
                    seconds = elapsed.Elapsed.TotalSeconds,
                    prompter_open = P("prompter") != null,
                };
            case "toggle_pause":
                await Pause();
                break;
            case "stop_recording":
            case "discard_recording":
            case "restart_recording":
                await Stop(cmd != "stop_recording", cmd == "restart_recording");
                break;
            case "ask":
                return MessageBox.Show(
                        this,
                        a.V("message"),
                        "Cuecast",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question
                    ) == DialogResult.Yes;
            case "open":
                if (a.B("directory"))
                {
                    using var d = new FolderBrowserDialog { InitialDirectory = Output };
                    return d.ShowDialog(this) == DialogResult.OK ? d.SelectedPath : null;
                }
                using (var d = new OpenFileDialog { Filter = "Google Desktop client|*.json" })
                    return d.ShowDialog(this) == DialogResult.OK ? d.FileName : null;
            case "save":
                using (
                    var d = new SaveFileDialog
                    {
                        InitialDirectory = GetDirectoryName(a.V("defaultPath")),
                        FileName = GetFileName(a.V("defaultPath")),
                        Filter = "MPEG-4|*.mp4|QuickTime|*.mov",
                        FilterIndex = s.V("format") == "mov" ? 2 : 1,
                    }
                )
                    return d.ShowDialog(this) == DialogResult.OK ? d.FileName : null;
            case "open_output_dir":
                Directory.CreateDirectory(Output);
                Open(Output);
                break;
            case "open_log_folder":
                Open(Data);
                break;
            case "open_acknowledgements":
                Open(Combine(Base, "CREDITS.txt"));
                break;
            case "open_original":
                Open("https://github.com/SecFathy/Cuecast");
                break;
            case "list_recordings":
                return Library();
            case "recording_meta":
            case "export_plan":
                return await Plan(a.V("path"));
            case "open_file":
            case "reveal_file":
            case "open_export":
                var file = Video(a.V("path"));
                if (cmd == "reveal_file" || a.B("reveal"))
                    Reveal(file);
                else
                    Open(file);
                break;
            case "trash_file":
                Trash(a.V("path"));
                break;
            case "export_recording":
                return Export(a["args"]);
            case "cancel_export":
                jobs.GetValueOrDefault(a.I("id"))?.Cancel();
                break;
            default:
                if (cmd.StartsWith("course"))
                    return await Course(cmd, a);
                throw new Exception("Unknown action " + cmd);
        }
        return null;
    }

    [STAThread]
    static void Main(string[] args)
    {
        System.Globalization.CultureInfo.CurrentCulture = System
            .Globalization
            .CultureInfo
            .InvariantCulture;
        test = args.Contains("--self-test");
        if (test)
        {
            Root = Combine(Root, "Build", "Checks", Id());
            Data = Combine(Root, "Data");
        }
        Directory.CreateDirectory(Data);
        using var gate = new Mutex(
            true,
            "Local\\CuecastWindows" + (test ? "Test" : ""),
            out var first
        );
        if (!first)
        {
            MessageBox.Show("Cuecast is already open. Use the tray icon to show it.", "Cuecast");
            return;
        }
        ApplicationConfiguration.Initialize();
        Application.ThreadException += (a, e) =>
        {
            Log(e.Exception);
            Environment.ExitCode = 1;
            if (!test)
                MessageBox.Show(e.Exception.Message, "Cuecast");
        };
        try
        {
            Application.Run(new Host());
        }
        catch (Exception ex)
        {
            Log(ex);
            Environment.ExitCode = 1;
            if (!test)
                MessageBox.Show(ex.Message, "Cuecast");
        }
    }
}
