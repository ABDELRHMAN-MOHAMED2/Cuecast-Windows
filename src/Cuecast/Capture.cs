using System.Text;
using NAudio.CoreAudioApi;
using NAudio.Wave;

sealed class AudioTake : IDisposable
{
    WasapiCapture capture;
    FileStream file;
    Stopwatch clock = new();
    object guard = new();
    public volatile float level;
    public volatile string error;
    int rate,
        channels;
    bool stopping;

    public AudioTake(string path, string mic)
    {
        if (mic == null)
            capture = new WasapiLoopbackCapture();
        else
        {
            using var en = new MMDeviceEnumerator();
            capture = new WasapiCapture(
                mic == "default"
                    ? en.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia)
                    : en.GetDevice(mic)
            );
        }
        var fmt = capture.WaveFormat;
        rate = fmt.SampleRate;
        channels = fmt.Channels;
        if (fmt.BitsPerSample != 32 || fmt.Encoding != WaveFormatEncoding.IeeeFloat)
            capture.WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, channels);
        Write(path + ".json", Node(new { rate, channels }));
        file = File.Create(path + ".pcm");
        capture.DataAvailable += (_, e) =>
        {
            lock (guard)
            {
                if (stopping)
                    return;
                try
                {
                    long ideal =
                        (long)(clock.Elapsed.TotalSeconds * rate) * channels * 4 - e.BytesRecorded;
                    if (ideal - file.Position > rate * channels * 4 * .12)
                    {
                        file.SetLength(ideal);
                        file.Position = ideal;
                    }
                    file.Write(e.Buffer, 0, e.BytesRecorded);
                    float peak = 0;
                    foreach (
                        float v in MemoryMarshal.Cast<byte, float>(
                            e.Buffer.AsSpan(0, e.BytesRecorded)
                        )
                    )
                        peak = Math.Max(peak, Math.Abs(v));
                    level = peak;
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }
            }
        };
        capture.RecordingStopped += (_, e) =>
        {
            if (!stopping)
                error = e.Exception?.Message ?? "Audio device disconnected";
        };
        try
        {
            clock.Start();
            capture.StartRecording();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        lock (guard)
        {
            if (stopping)
                return;
            stopping = true;
            try
            {
                long expected = (long)(clock.Elapsed.TotalSeconds * rate) * channels * 4;
                if (expected > file.Length)
                    file.SetLength(expected);
            }
            catch (Exception ex)
            {
                Log(ex.Message);
            }
            finally
            {
                file.Dispose();
            }
        }
        try
        {
            capture.StopRecording();
            capture.Dispose();
        }
        catch { }
    }
}

partial class Host
{
    readonly Stopwatch elapsed = new();
    System.Windows.Forms.Timer tick = new() { Interval = 32 };
    long lastBeat,
        lastSpace;
    Process ff;
    CaptureJob captureJob;
    AudioTake mic,
        sys;
    int take;
    JsonNode args;
    string project;
    bool quitAfter,
        pausedBusy,
        stopPending,
        cancelCount;
    int outW,
        outH;
    string err;
    DateTime launched;

    static ProcessStartInfo Tool(string name, params string[] args)
    {
        var local = Combine(Base, name + ".exe");
        var p = new ProcessStartInfo(File.Exists(local) ? local : name + ".exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            RedirectStandardInput = true,
        };
        foreach (var x in args)
            p.ArgumentList.Add(x);
        return p;
    }

    static (int w, int h) Fit(int w, int h, string preset)
    {
        int cap = preset switch
        {
            "high" => 1080,
            "medium" => 720,
            "low" => 540,
            _ => int.TryParse(preset, out var c) ? c : 100000,
        };
        double scale = Math.Min(
            1,
            Math.Min(cap / (double)Math.Min(w, h), cap * 16d / 9 / Math.Max(w, h))
        );
        return (
            Math.Max(2, (int)Math.Round(w * scale) & ~1),
            Math.Max(2, (int)Math.Round(h * scale) & ~1)
        );
    }

    void Status(string st)
    {
        state = st;
        Emit("recording-state", new { state, seconds = elapsed.Elapsed.TotalSeconds });
    }

    void Ready(
        string path = null,
        string error = null,
        bool discarded = false,
        bool cancelled = false
    )
    {
        state = "idle";
        tick.Stop();
        elapsed.Reset();
        ring?.Dispose();
        ring = null;
        Dismiss("hud");
        Dismiss("countdown");
        Icons(false);
        KeysOn(true);
        Emit("prompter-control", "pause");
        Surface();
        Emit(
            "recording-state",
            new
            {
                state,
                path,
                finished = path != null,
                error,
                discarded,
                cancelled,
            }
        );
        if (quitAfter)
            BeginInvoke(Close);
    }

    static long Free(string dir) => new DriveInfo(GetPathRoot(dir)).AvailableFreeSpace;

    Rectangle Target(JsonNode a)
    {
        if (a.V("mode") == "window")
        {
            var h = (nint)a.I("window_id");
            GetWindowThreadProcessId(h, out var pid);
            if (
                !IsWindow(h)
                || IsIconic(h)
                || !test && (!eligible.TryGetValue(h, out int expected) || pid != expected)
            )
                throw new Exception("Select a visible window again.");
            return Box(h);
        }
        var b = Display(a.I("display_id", 1)).Bounds;
        if (a.V("mode") != "area")
            return b;
        var ar = a["area"];
        var area = new Rectangle(b.X + ar.I("x"), b.Y + ar.I("y"), ar.I("width"), ar.I("height"));
        if (!b.Contains(area) || area.Width < 16 || area.Height < 16)
            throw new Exception("Select the area again.");
        return area;
    }

    async Task Start(JsonNode options)
    {
        if (state != "idle")
            return;
        args = options.DeepClone();
        var b = Target(args);
        if (Free(Output) < 700_000_000)
            throw new Exception("Free at least 700 MB on the recording drive.");
        (outW, outH) = Fit(b.Width, b.Height, args.V("resolution"));
        cancelCount = stopPending = pausedBusy = false;
        project = null;
        take = 0;
        elapsed.Reset();
        Status("countdown");
        KeysOn(true);
        try
        {
            if (args.B("camera"))
            {
                var cam =
                    P("camera") ?? throw new Exception("Turn the camera off and on to reconnect.");
                if (
                    !test
                    && await cam.web.ExecuteScriptAsync(
                        "document.querySelector('video').readyState>=2"
                    ) != "true"
                )
                    throw new Exception(
                        "The camera is not ready. Check Windows camera permissions or switch the camera off."
                    );
                if (!b.Contains(cam.Bounds))
                    cam.Location = new Point(b.Right - cam.Width - 18, b.Bottom - cam.Height - 18);
            }
            Hide();
            if (args.B("hide_icons"))
                Icons(true);
            int n = args.I("countdown");
            if (n > 0 && !cancelCount)
            {
                await Popup(
                    "countdown",
                    new Rectangle(
                        b.Left + (b.Width - 170) / 2,
                        b.Top + (b.Height - 170) / 2,
                        170,
                        170
                    ),
                    "?n=" + n
                );
                for (int i = 0; i < n * 10 && !cancelCount; i++)
                    await Task.Delay(100);
                Dismiss("countdown");
            }
            if (cancelCount)
            {
                Ready(cancelled: true);
                return;
            }
            var box = Screen.FromRectangle(b).WorkingArea;
            await Popup(
                "hud",
                new Rectangle(box.Left + (box.Width - 590) / 2, box.Bottom - 88, 590, 66)
            );
            if (cancelCount)
            {
                Ready(cancelled: true);
                return;
            }
            if (pages.Values.Any(f => f.role is "prompter" or "hud" && !f.Protected))
                throw new Exception("Windows could not protect the script. Capture cancelled.");
            project = Combine(
                Output,
                "Cuecast " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss-fff") + ".cuecast"
            );
            Directory.CreateDirectory(project);
            Write(Combine(project, "pending.json"), args);
            tick.Tick -= Beat;
            tick.Tick += Beat;
            tick.Start();
            await BeginTake();
        }
        catch (Exception e)
        {
            Log(e);
            await EndTake();
            Ready(error: e.Message);
        }
    }

    string Graph()
    {
        var b = Target(args);
        bool win = args.V("mode") == "window";
        var d = Display(args.I("display_id", 1)).Bounds;
        var monitor = MonitorFromPoint(new Point(d.Left + 1, d.Top + 1), 2);
        string what = win ? "hwnd=" + args.I("window_id") : "hmonitor=" + monitor;
        int fps = args.I("fps", 30);
        string input =
            $"gfxcapture={what}:output_fmt=bgra:max_framerate={fps}:resize_mode=scale_aspect:capture_cursor="
            + (args.B("show_cursor") ? 1 : 0)
            + ",hwdownload,format=bgra,setpts=PTS-STARTPTS";
        if (args.V("mode") == "area")
            input += $",crop={b.Width}:{b.Height}:{b.X - d.X}:{b.Y - d.Y}";
        if (win && args.B("camera") && P("camera") is Page cam)
        {
            int x = Math.Clamp(cam.Left - b.Left, 0, Math.Max(0, b.Width - cam.Width)),
                y = Math.Clamp(cam.Top - b.Top, 0, Math.Max(0, b.Height - cam.Height));
            input +=
                $"[bg];gfxcapture=hwnd={cam.Handle}:capture_cursor=0:max_framerate=30:output_fmt=bgra,hwdownload,format=bgra,setpts=PTS-STARTPTS,format=yuva420p";
            if (argsCameraCircle())
                input +=
                    @",geq=lum='lum(X,Y)':cb='cb(X,Y)':cr='cr(X,Y)':a='if(lte(hypot(X-min(W,H)/2,Y-min(W,H)/2),min(W,H)/2-6),255,0)'";
            input += $"[face];[bg][face]overlay={x}:{y}:eof_action=repeat";
        }
        return input
            + $",fps={fps},scale={outW}:{outH}:flags=fast_bilinear,setsar=1,format=yuv420p";
    }

    bool argsCameraCircle() => s.V("camera_shape") == "circle";

    async Task BeginTake()
    {
        Status("starting");
        string tag = (++take).ToString("D4");
        var stem = Combine(project, tag);
        err = null;
        var proc = new Process();
        string codec = args.V("codec") == "hevc" ? "libx265" : "libx264";
        var input = Graph();
        proc.StartInfo = Tool(
            "ffmpeg",
            "-hide_banner",
            "-loglevel",
            "error",
            "-stats_period",
            "0.1",
            "-progress",
            "pipe:1",
            "-filter_complex",
            input,
            "-c:v",
            codec,
            "-threads",
            "6",
            "-preset",
            "ultrafast",
            "-tune",
            "zerolatency",
            "-crf",
            codec == "libx265" ? "26" : "20",
            "-g",
            (args.I("fps") * 2).ToString(),
            "-f",
            "segment",
            "-segment_time",
            "300",
            "-segment_format_options",
            "cluster_time_limit=1500",
            "-reset_timestamps",
            "1",
            stem + "-%05d.mkv"
        );
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var log = new StringBuilder();
        proc.OutputDataReceived += (o, e) =>
        {
            if (
                e.Data?.StartsWith("frame=") == true
                && int.TryParse(e.Data[6..], out var count)
                && count > 0
            )
                first.TrySetResult();
        };
        proc.ErrorDataReceived += (o, e) =>
        {
            if (e.Data != null && log.Length < 4096)
                log.AppendLine(e.Data);
        };
        proc.EnableRaisingEvents = true;
        proc.Exited += (_, _) =>
        {
            if (!IsDisposed)
                BeginInvoke(async () =>
                {
                    if (ff != proc)
                        return;
                    err = log.ToString();
                    if (string.IsNullOrWhiteSpace(err))
                        err = "The capture source closed.";
                    Log(err);
                    first.TrySetException(new Exception(err));
                    if (state == "recording")
                        await Stop();
                });
        };
        // Start audio before the first frame, then trim encoder start-up time from each take.
        if (args.V("mic_id") != "")
            mic = new AudioTake(stem + "-microphone", args.V("mic_id"));
        if (args.B("system_audio"))
            sys = new AudioTake(stem + "-system-audio", null);
        launched = DateTime.UtcNow;
        proc.Start();
        ff = proc;
        captureJob = new CaptureJob(proc);
        proc.BeginErrorReadLine();
        proc.BeginOutputReadLine();
        await first.Task.WaitAsync(TimeSpan.FromSeconds(12));
        elapsed.Start();
        Status("recording");
        if (args.B("prompter_auto"))
            Emit("prompter-control", "play");
        if (stopPending || quitAfter)
        {
            stopPending = false;
            await Stop();
        }
    }

    async Task EndTake()
    {
        elapsed.Stop();
        var proc = ff;
        ff = null;
        if (proc != null && !proc.HasExited)
            try
            {
                proc.StandardInput.WriteLine("q");
                proc.StandardInput.Flush();
            }
            catch { }
        mic?.Dispose();
        mic = null;
        sys?.Dispose();
        sys = null;
        if (proc == null)
            return;
        if (!proc.HasExited)
        {
            try
            {
                await proc.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch
            {
                if (!proc.HasExited)
                    proc.Kill();
                await proc.WaitForExitAsync();
            }
        }
        proc.Dispose();
        captureJob?.Dispose();
        captureJob = null;
    }

    async Task Pause()
    {
        if (pausedBusy || state is not ("recording" or "paused"))
            return;
        pausedBusy = true;
        try
        {
            if (state == "recording")
            {
                Status("paused");
                Emit("prompter-control", "pause");
                await EndTake();
            }
            else
                await BeginTake();
        }
        catch (Exception ex)
        {
            err = ex.Message;
            Log(ex);
            Status("paused");
            await EndTake();
        }
        finally
        {
            pausedBusy = false;
        }
        if (err != null || stopPending || quitAfter)
            await Stop();
    }

    async void Beat(object sender, EventArgs e)
    {
        if (state != "recording")
            return;
        if (P("prompter") is Page prompt && !prompt.Protected)
        {
            Dismiss("prompter");
            err = "The prompter closed because Windows stopped protecting it.";
            await Stop();
            return;
        }
        if (args.B("show_clicks") && args.V("mode") != "window")
            ClickEffect();
        long t = Environment.TickCount64;
        if (t - lastBeat < 100)
            return;
        lastBeat = t;
        Emit(
            "audio-levels",
            new
            {
                has_mic = mic != null,
                has_system = sys != null,
                mic = mic?.level ?? 0,
                system = sys?.level ?? 0,
                paused = false,
            }
        );
        if (mic != null)
            mic.level = 0;
        if (sys != null)
            sys.level = 0;
        Emit("recording-tick", elapsed.Elapsed.TotalSeconds);
        if (t - lastSpace < 2000)
            return;
        lastSpace = t;
        try
        {
            if (
                Free(project)
                < Math.Max(
                    450_000_000,
                    Directory.GetFiles(project).Sum(p => new FileInfo(p).Length) * 1.15
                        + 180_000_000
                )
            )
                err = "Recording stopped to reserve space for saving.";
            if (args.V("mode") == "window" && !IsWindow(args.I("window_id")))
                err = "The window was closed.";
            if (mic?.error != null || sys?.error != null)
                err = mic?.error ?? sys?.error;
            if (err != null)
                await Stop();
        }
        catch (Exception exc)
        {
            Log(exc);
            err = exc.Message;
            await Stop();
        }
    }

    async Task Stop(bool discard = false, bool restart = false)
    {
        if (state is "idle" or "processing")
            return;
        if (state == "countdown")
        {
            cancelCount = true;
            return;
        }
        if (state == "starting" || pausedBusy)
        {
            stopPending = true;
            return;
        }
        Status("processing");
        tick.Stop();
        ring?.Dispose();
        ring = null;
        Dismiss("hud");
        Icons(false);
        Emit("prompter-control", "pause");
        try
        {
            await EndTake();
            if (discard)
            {
                if (Directory.Exists(project))
                    Recycle(project);
                Ready(discarded: true);
                if (restart && !quitAfter)
                    await Start(args);
                return;
            }
            Surface();
            string result = await Finish(project);
            Ready(Slash(result), err);
        }
        catch (Exception ex)
        {
            Log(ex);
            Ready(
                error: "Could not finish the video. Recovery files kept in "
                    + project
                    + ". "
                    + ex.Message
            );
        }
    }
}
