partial class Host
{
    int testHandle;

    object FakeSources() =>
        new
        {
            displays = Screen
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
                .ToArray(),
            windows = new[]
            {
                new
                {
                    id = testHandle,
                    app = "Cuecast Test",
                    title = "Test pattern",
                    width = 640,
                    height = 360,
                },
            },
        };

    async Task Smoke()
    {
        Log("UI ready");
        await Task.Delay(750);
        Log(
            await web.ExecuteScriptAsync(
                "JSON.stringify([S.mode,document.getElementById('pageTitle').innerText,document.getElementById('recordKb').innerText,document.getElementById('qualitySelect').value])"
            )
        );
        using var pattern = new Form
        {
            BackColor = Color.Teal,
            FormBorderStyle = FormBorderStyle.None,
            StartPosition = FormStartPosition.Manual,
            Bounds = new Rectangle(70, 100, 640, 360),
            TopMost = true,
        };
        pattern.Paint += (a, e) =>
        {
            e.Graphics.FillEllipse(Brushes.Pink, (Environment.TickCount & 255), 40, 88, 88);
            e.Graphics.DrawString(
                "Cuecast Windows • test",
                SystemFonts.CaptionFont,
                Brushes.White,
                36,
                180
            );
        };
        using var clock = new System.Windows.Forms.Timer { Interval = 42 };
        clock.Tick += (a, b) => pattern.Invalidate();
        clock.Start();
        pattern.Show();
        await Prompt();
        Log("prompter protected=" + P("prompter").Protected);
        var opts = Node(
            new
            {
                mode = "window",
                window_id = (int)pattern.Handle,
                resolution = "720",
                fps = 30,
                codec = "h264",
                format = "mp4",
                show_cursor = false,
                countdown = 0,
                prompter_auto = true,
            }
        );
        await Start(opts);
        Log("start " + state);
        if (state != "recording")
            throw new Exception("Start failed");
        await Task.Delay(1300);
        await Pause();
        Log("pause " + state);
        await Task.Delay(300);
        await Pause();
        Log("resume " + state);
        await Task.Delay(1300);
        await Stop();
        Log("stop " + state);
        string path = Movie(project);
        Log(await Probe(path));
        var recovery = Combine(Output, "Recovery.cuecast");
        Directory.CreateDirectory(recovery);
        File.Copy(path, Combine(recovery, "source.mp4"));
        await Run(FF("-i", path, "-c", "copy", Combine(recovery, "0001-00000.mkv")));
        Write(Combine(recovery, "pending.json"), opts);
        foreach (var name in new[] { "microphone", "system-audio" })
        {
            var file = Combine(recovery, "0001-" + name);
            Write(file + ".json", Node(new { rate = 48000, channels = 2 }));
            await Run(
                FF(
                    "-f",
                    "lavfi",
                    "-i",
                    "sine=frequency=" + (name == "microphone" ? "440" : "800") + ":duration=4",
                    "-ar",
                    "48000",
                    "-ac",
                    "2",
                    "-f",
                    "f32le",
                    file + ".pcm"
                )
            );
        }
        await Recover();
        Log("recovered " + await Probe(Movie(recovery)));
        var dest = Combine(Output, "Export.mov");
        await Mix(
            Movie(recovery),
            dest,
            Node(new { mic_volume = 0.35, system_volume = 1.25 }),
            "low",
            true
        );
        Log("export " + await Probe(dest));
        Log("library " + JsonSerializer.Serialize(Library()));
        await web.ExecuteScriptAsync(
            "document.getElementById('doneOverlay').classList.remove('show');go('record')"
        );
        await web.ExecuteScriptAsync(
            "go('prompter');document.getElementById('toasts').replaceChildren()"
        );
        await Task.Delay(450);
        using (var png = File.Create(Combine(Data, "interface.png")))
            await web.CoreWebView2.CapturePreviewAsync(
                Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,
                png
            );
        if (Environment.GetCommandLineArgs().Contains("--area-check"))
        {
            pattern.Activate();
            pattern.BringToFront();
            var prom = P("prompter");
            prom.Bounds = new Rectangle(164, 175, 435, 202);
            prom.Activate();
            await Task.Delay(500);
            var disp = Array.FindIndex(Screen.AllScreens, d => d.Primary) + 1;
            await Start(
                Node(
                    new
                    {
                        mode = "area",
                        display_id = disp,
                        area = new
                        {
                            x = 90,
                            y = 120,
                            width = 600,
                            height = 320,
                        },
                        resolution = "native",
                        codec = "h264",
                        format = "mp4",
                        fps = 30,
                        show_cursor = false,
                        countdown = 0,
                    }
                )
            );
            Log("area " + state);
            if (state != "recording")
                throw new Exception("Area test failed");
            await Task.Delay(1400);
            await Stop();
            Log("area probe " + await Probe(Movie(project)));
            await Run(FF("-i", Movie(project), "-frames:v", "1", Combine(Data, "exclusion.png")));
            using (var frame = new Bitmap(Combine(Data, "exclusion.png")))
            {
                var pixel = frame.GetPixel(385, 166);
                Log("overlay pixel " + pixel);
                if (pixel.R > 30 || pixel.G < 100 || pixel.B < 100)
                    throw new Exception("Exclusion verification failed");
            }
        }
        var course = await Course("course_save", Node(new { name = "كورس تجريبي" }));
        await Course(
            "course_add_tutorial",
            Node(
                new
                {
                    args = new
                    {
                        course,
                        name = "درس تجريبي",
                        path = Movie(recovery),
                        preset = "high",
                    },
                }
            )
        );
        for (int i = 0; i < 300 && lessons.Count > 0; i++)
            await Task.Delay(100);
        var lesson = courses[0]["tutorials"][0];
        Log("course " + lesson);
        if (lesson.V("status") != "saved" || !File.Exists(lesson.V("path")))
            throw new Exception("Course test failed");
        var counts = Node(Sources());
        Log(
            "Enumerated displays="
                + counts["displays"].AsArray().Count
                + ", windows="
                + counts["windows"].AsArray().Count
        );
        testHandle = (int)pattern.Handle;
        var badge = new Page("camera")
        {
            host = this,
            Bounds = new Rectangle(525, 275, 150, 150),
            BackColor = Color.Orange,
        };
        badge.Controls.Clear();
        badge.Shape();
        badge.Show();
        pages["camera"] = badge;
        badge.Paint += (a, e) => e.Graphics.FillEllipse(Brushes.Violet, 55, 60, 24, 24);
        clock.Tick += (a, b) => badge.Invalidate();
        await web.ExecuteScriptAsync(
            "document.getElementById('doneOverlay').classList.remove('show');go('record');save({mode:'window',window_id:"
                + testHandle
                + ",camera_enabled:true,countdown:0,mic_id:'',system_audio:false,show_cursor:false}).then(()=>document.getElementById('recordBtn').click())"
        );
        for (int i = 0; i < 170 && state != "recording"; i++)
            await Task.Delay(100);
        if (state != "recording")
            throw new Exception("Recording via UI with synthetic camera failed");
        await Task.Delay(1200);
        await P("hud").web.ExecuteScriptAsync("document.getElementById('stop').click()");
        for (int i = 0; i < 150 && state != "idle"; i++)
            await Task.Delay(100);
        if (state != "idle")
            throw new Exception("Stop from HUD failed");
        await Run(FF("-i", Movie(project), "-frames:v", "1", Combine(Data, "bubble.png")));
        pages.Remove("camera");
        badge.Close();
        Log("PASS");
        Close();
    }
}
