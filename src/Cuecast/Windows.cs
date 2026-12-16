using Microsoft.Win32;

partial class Host
{
    string[] names = ["record", "pause", "prompter"],
        defaults = ["Ctrl+Shift+Digit9", "Ctrl+Shift+Digit8", "Ctrl+Shift+Digit0"];

    static string Label(string raw) =>
        raw.Replace("Digit", "").Replace("Key", "").Replace("Cmd", "Win");

    object KeyList() =>
        names
            .Select(
                (action, i) =>
                    new
                    {
                        action,
                        label = Label(s["keys"].V(action)),
                        default_label = Label(defaults[i]),
                        is_default = s["keys"].V(action) == defaults[i],
                    }
            )
            .ToArray();

    bool Register(int i, string raw)
    {
        if (raw == "")
            return true;
        var parts = raw.Split('+');
        var k = parts
            .Last()
            .Replace("Digit", "D")
            .Replace("Key", "")
            .Replace("Arrow", "")
            .Replace("Numpad", "NumPad");
        uint mod = 0x4000;
        foreach (var p in parts.SkipLast(1))
            mod |= p switch
            {
                "Ctrl" => 2u,
                "Alt" => 1u,
                "Shift" => 4u,
                "Cmd" => 8u,
                _ => 0u,
            };
        if (
            !Enum.TryParse<Keys>(k, true, out var key)
            || (mod == 0x4000 && (key < Keys.F1 || key > Keys.F24))
        )
            return false;
        return RegisterHotKey(Handle, i + 20, mod, (uint)key);
    }

    void KeysOn(bool on)
    {
        if (test)
            return;
        for (int i = 0; i < 3; i++)
        {
            UnregisterHotKey(Handle, i + 20);
            if (
                on
                && (i == 0 || state is "recording" or "paused" or "starting" or "countdown")
                && !Register(i, s["keys"].V(names[i]))
            )
                notices.Add("Shortcut unavailable: " + Label(s["keys"].V(names[i])));
        }
    }

    object SetKey(JsonNode a)
    {
        int i = Array.IndexOf(names, a.V("action"));
        string key = a.V("accel", defaults[i]);
        if (key != "" && names.Any(n => n != names[i] && key == s["keys"].V(n)))
            throw new Exception("That shortcut is already assigned.");
        if (!Register(i, key))
            throw new Exception(
                "Shortcut unavailable. Use Ctrl, Alt or Shift with a letter or number."
            );
        UnregisterHotKey(Handle, i + 20);
        s["keys"][names[i]] = key;
        Write(config, s);
        var list = KeyList();
        Emit("shortcuts-changed", list);
        return list;
    }

    async Task RecordKey()
    {
        if (state == "idle")
            Emit("shortcut-start");
        else
            await Stop();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x312)
        {
            int id = m.WParam.ToInt32();
            BeginInvoke(async () =>
            {
                if (id == 20)
                    await RecordKey();
                if (id == 21)
                    await Pause();
                if (id == 22)
                {
                    if (P("prompter") == null)
                        await Prompt();
                    Emit("prompter-control", "toggle");
                }
            });
        }
        base.WndProc(ref m);
    }

    void Lock(object sender, SessionSwitchEventArgs e)
    {
        if (
            e.Reason == SessionSwitchReason.SessionLock
            || e.Reason == SessionSwitchReason.ConsoleDisconnect
        )
            AutoPause();
    }

    void Power(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend)
            AutoPause();
    }

    void AutoPause()
    {
        if (IsHandleCreated)
            BeginInvoke(async () =>
            {
                if (state == "recording")
                    await Pause();
                else if (state is "countdown" or "starting")
                    await Stop();
            });
    }

    void Icons(bool hide)
    {
        string mark = Combine(Data, "restore-icons");
        if (test || !hide && !File.Exists(mark))
            return;
        nint list = 0;
        EnumWindows(
            (h, _) =>
            {
                var shell = FindWindowEx(h, 0, "SHELLDLL_DefView", null);
                if (shell != 0)
                    list = FindWindowEx(shell, 0, "SysListView32", null);
                return list == 0;
            },
            0
        );
        if (list == 0)
            return;
        if (hide && IsWindowVisible(list))
        {
            File.WriteAllText(mark, "hidden");
            ShowWindow(list, 0);
        }
        if (!hide)
        {
            ShowWindow(list, 8);
            File.Delete(mark);
        }
    }

    class Ring : Form
    {
        public Ring()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.Magenta;
            TransparencyKey = Color.Magenta;
            Size = new Size(76, 76);
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
        }

        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80000 | 0x20 | 0x08000000;
                return cp;
            }
        }
        public float radius;

        protected override void OnPaint(PaintEventArgs e)
        {
            using var pen = new Pen(Color.FromArgb(150, 89, 255), 4);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.DrawEllipse(pen, 38 - radius, 38 - radius, radius * 2, radius * 2);
        }
    }

    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int key);

    Ring ring;
    bool down;
    long lastClick;

    void ClickEffect()
    {
        bool now = GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0;
        if (now && !down)
        {
            lastClick = Environment.TickCount64;
            ring ??= new Ring();
            ring.Location = new Point(Cursor.Position.X - 38, Cursor.Position.Y - 38);
            ring.Show();
        }
        down = now;
        if (ring == null)
            return;
        long ms = Environment.TickCount64 - lastClick;
        if (ms >= 400)
            ring.Hide();
        else
        {
            ring.radius = 10 + ms / 16f;
            ring.Invalidate();
        }
    }
}
