using System.Text.RegularExpressions;
using Microsoft.VisualBasic.FileIO;

partial class Host
{
    static async Task<string> Run(
        ProcessStartInfo info,
        CancellationToken ct = default,
        Action<double> progress = null
    )
    {
        using var p = Process.Start(info);
        p.StandardInput.Close();
        using var reg = ct.Register(() =>
        {
            try
            {
                p.Kill();
            }
            catch { }
        });
        var stderr = p.StandardError.ReadToEndAsync();
        var text = new System.Text.StringBuilder();
        while (await p.StandardOutput.ReadLineAsync() is string line)
        {
            if (progress != null)
            {
                if (line.StartsWith("out_time_us=") && double.TryParse(line[12..], out var us))
                    progress(us / 1e6);
            }
            else
                text.AppendLine(line);
        }
        await p.WaitForExitAsync();
        ct.ThrowIfCancellationRequested();
        var err = await stderr;
        if (p.ExitCode != 0)
            throw new Exception(
                err.Length == 0 ? "Media processing failed." : err[..Math.Min(650, err.Length)]
            );
        return text.ToString();
    }

    static ProcessStartInfo FF(params string[] a) => Tool("ffmpeg", ["-v", "error", "-y", .. a]);

    static async Task<JsonNode> Probe(string p) =>
        JsonNode.Parse(
            await Run(
                Tool(
                    "ffprobe",
                    "-v",
                    "error",
                    "-show_entries",
                    "format=duration:stream=width,height,codec_name,codec_type",
                    "-of",
                    "json",
                    p
                )
            )
        );

    static string Video(string p)
    {
        p = GetFullPath(p);
        if (Directory.Exists(p))
            p = Movie(p);
        if (
            !File.Exists(p)
            || !new[] { ".mp4", ".mov" }.Contains(GetExtension(p).ToLowerInvariant())
        )
            throw new Exception("Video not found.");
        return p;
    }

    static string Movie(string dir) =>
        Combine(
            dir,
            File.Exists(Combine(dir, "recording.mov")) ? "recording.mov" : "recording.mp4"
        );

    static void Recycle(string path)
    {
        if (Directory.Exists(path))
            FileSystem.DeleteDirectory(
                path,
                UIOption.OnlyErrorDialogs,
                RecycleOption.SendToRecycleBin
            );
        else
            FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
    }

    void Trash(string path)
    {
        string file = Video(path),
            dir = GetDirectoryName(file);
        if (
            !dir.EndsWith(".cuecast")
            || GetDirectoryName(dir) != TrimEndingDirectorySeparator(GetFullPath(Output))
            || !File.Exists(Combine(dir, "project.json"))
        )
            throw new Exception("Only Cuecast projects can be moved to the Recycle Bin.");
        Recycle(dir);
    }

    object Library()
    {
        Directory.CreateDirectory(Output);
        return Directory
            .EnumerateDirectories(Output, "*.cuecast")
            .Where(d => File.Exists(Combine(d, "project.json")) && File.Exists(Movie(d)))
            .Select(d =>
            {
                var f = new FileInfo(Movie(d));
                return new
                {
                    kind = "project",
                    name = GetFileNameWithoutExtension(d),
                    path = Slash(f.FullName),
                    modified = new DateTimeOffset(f.LastWriteTimeUtc).ToUnixTimeMilliseconds(),
                    size = Directory.GetFiles(d).Sum(x => new FileInfo(x).Length),
                };
            })
            .OrderByDescending(f => f.modified)
            .ToArray();
    }

    async Task<object> Plan(string file)
    {
        file = Video(file);
        var dir = GetDirectoryName(file);
        var meta = await Probe(file);
        var st = meta["streams"][0];
        double duration = meta["format"].D("duration");
        int width = st.I("width"),
            height = st.I("height");
        var thumb = Combine(dir, "preview.jpg");
        if (!File.Exists(thumb))
            try
            {
                await Run(
                    FF(
                        "-ss",
                        Math.Min(1, duration / 3).ToString(),
                        "-i",
                        file,
                        "-frames:v",
                        "1",
                        "-vf",
                        "scale=480:-2",
                        thumb
                    )
                );
            }
            catch { }
        string thumbnail = File.Exists(thumb)
            ? "data:image/jpeg;base64," + Convert.ToBase64String(File.ReadAllBytes(thumb))
            : null;
        var opts = Read(Combine(dir, "project.json"));
        long size = new FileInfo(file).Length;
        var presets = new[] { "original", "high", "medium", "low" }
            .Select(key =>
            {
                var (w, h) = Fit(width, height, key);
                long bytes = (long)((w * (double)h * 4.8 + 192000) * duration / 8);
                return new
                {
                    key,
                    label = char.ToUpper(key[0]) + key[1..],
                    width = w,
                    height = h,
                    bytes_hevc = key == "original" ? size : (long)(bytes * .65),
                    bytes_h264 = key == "original" ? size : bytes,
                };
            })
            .ToArray();
        return new
        {
            title = GetFileNameWithoutExtension(dir),
            default_dir = Slash(Output),
            width,
            height,
            duration,
            thumbnail,
            presets,
            is_project = true,
            has_mic = File.Exists(Combine(dir, "microphone.m4a")),
            has_system = File.Exists(Combine(dir, "system-audio.m4a")),
            mic_volume = opts.D("mic_volume", 1),
            system_volume = opts.D("system_volume", 1),
        };
    }

    static async Task Mix(
        string input,
        string dest,
        JsonNode opts,
        string preset = "original",
        bool hevc = false,
        CancellationToken ct = default,
        Action<double> report = null
    )
    {
        string dir = GetDirectoryName(input);
        double dur = 0;
        List<string> a = ["-i", input];
        List<string> filters = [];
        foreach (var track in new[] { "microphone", "system-audio" })
        {
            var path = Combine(dir, track + ".m4a");
            if (!File.Exists(path))
                continue;
            int i = filters.Count + 1;
            double volume = Math.Clamp(
                opts.D(i == 1 && track == "microphone" ? "mic_volume" : "system_volume", 1),
                0,
                2
            );
            a.AddRange(["-i", path]);
            filters.Add($"[{i}:a]volume={volume}[a{i}]");
        }
        if (filters.Count > 0)
        {
            filters.Add(
                (
                    filters.Count == 2
                        ? "[a1][a2]amix=inputs=2:normalize=0:duration=longest,"
                        : "[a1]"
                ) + "alimiter=limit=0.98:latency=1[a]"
            );
            a.AddRange([
                "-filter_complex",
                string.Join(';', filters),
                "-map",
                "0:v",
                "-map",
                "[a]",
                "-c:a",
                "aac",
                "-b:a",
                "192k",
            ]);
        }
        else
            a.AddRange(["-map", "0:v", "-map", "0:a?", "-c:a", "copy"]);
        var meta = await Probe(input);
        var stream = meta["streams"][0];
        dur = meta["format"].D("duration");
        if (preset == "original")
        {
            a.AddRange(["-c:v", "copy"]);
            hevc = stream.V("codec_name") == "hevc";
        }
        else
        {
            var (w, h) = Fit(stream.I("width"), stream.I("height"), preset);
            a.AddRange([
                "-vf",
                $"scale={w}:{h}:flags=lanczos",
                "-c:v",
                hevc ? "libx265" : "libx264",
                "-threads",
                "6",
                "-preset",
                "veryfast",
                "-crf",
                hevc ? "26" : "21",
                "-pix_fmt",
                "yuv420p",
            ]);
        }
        if (hevc)
            a.AddRange(["-tag:v", "hvc1"]);
        var temp = Combine(GetDirectoryName(dest), ".cue-" + Id() + GetExtension(dest));
        a.AddRange(["-movflags", "+faststart", "-progress", "pipe:1", temp]);
        try
        {
            await Run(
                FF(a.ToArray()),
                ct,
                t => report?.Invoke(Math.Clamp(t / Math.Max(.1, dur), 0, .99))
            );
            ct.ThrowIfCancellationRequested();
            File.Move(temp, dest, true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    // Trim each take to the measured video duration. Preserve both source tracks.
    static async Task<string> Finish(string dir)
    {
        var pending = Combine(dir, "pending.json");
        var options = Read(pending);
        var parts = new List<string>();
        var timings = new List<(string tag, double seconds)>();
        foreach (
            var group in Directory
                .GetFiles(dir, "????-?????.mkv")
                .Where(p => Regex.IsMatch(GetFileName(p), @"^\d{4}-\d{5}\.mkv$"))
                .Order()
                .GroupBy(p => GetFileName(p)[..4])
        )
        {
            double total = 0;
            foreach (var path in group)
            {
                try
                {
                    var info = await Probe(path);
                    var sec = info["format"].D("duration");
                    if (sec <= 0)
                    {
                        var repair = path + ".fixed.mkv";
                        await Run(FF("-i", path, "-c", "copy", repair));
                        sec = (await Probe(repair))["format"].D("duration");
                        File.Move(repair, path, true);
                    }
                    if (sec <= 0)
                        continue;
                    total += sec;
                    parts.Add(path);
                }
                catch (Exception e)
                {
                    Log("Recovery: " + e.Message);
                }
            }
            if (total > 0)
                timings.Add((group.Key, total));
        }
        if (parts.Count == 0)
            throw new Exception("No complete frames were saved.");
        string list = Combine(dir, "takes.txt"),
            video = Combine(dir, "joined.mkv");
        File.WriteAllLines(
            list,
            parts.Select(x => "file '" + GetFileName(x) + "'"),
            new System.Text.UTF8Encoding(false)
        );
        await Run(FF("-f", "concat", "-safe", "1", "-i", list, "-c:v", "copy", video));
        var trash = new List<string> { list, video };
        trash.AddRange(parts);
        foreach (string name in new[] { "microphone", "system-audio" })
        {
            var spec = timings
                .Select(t => Combine(dir, t.tag + "-" + name + ".json"))
                .FirstOrDefault(File.Exists);
            if (spec == null)
                continue;
            var fmt = Read(spec);
            var rate = fmt.I("rate");
            int ch = fmt.I("channels");
            if (rate < 8000 || rate > 384000 || ch < 1 || ch > 32)
                throw new Exception("Invalid audio format");
            var psi = FF(
                "-f",
                "f32le",
                "-ar",
                rate.ToString(),
                "-ac",
                ch.ToString(),
                "-i",
                "pipe:0",
                "-ar",
                "48000",
                "-ac",
                "2",
                "-c:a",
                "aac",
                "-b:a",
                "192k",
                Combine(dir, name + ".m4a")
            );
            using var p = Process.Start(psi);
            var er = p.StandardError.ReadToEndAsync();
            var output = p.StandardInput.BaseStream;
            byte[] buf = new byte[131072];
            try
            {
                foreach (var (tag, seconds) in timings)
                {
                    string raw = Combine(dir, tag + "-" + name + ".pcm");
                    long need = (long)Math.Round(seconds * rate) * ch * 4;
                    if (File.Exists(raw))
                    {
                        var part = Read(ChangeExtension(raw, "json"));
                        if (part.I("rate") != rate || part.I("channels") != ch)
                            throw new Exception("Audio device format changed between takes.");
                        using var stream = File.OpenRead(raw);
                        stream.Position = Math.Max(0, stream.Length - need);
                        while (need > 0)
                        {
                            int n = await stream.ReadAsync(
                                buf.AsMemory(0, (int)Math.Min(buf.Length, need))
                            );
                            if (n == 0)
                                break;
                            await output.WriteAsync(buf.AsMemory(0, n));
                            need -= n;
                        }
                        trash.Add(raw);
                        trash.Add(ChangeExtension(raw, "json"));
                    }
                    Array.Clear(buf);
                    while (need > 0)
                    {
                        int n = (int)Math.Min(buf.Length, need);
                        await output.WriteAsync(buf.AsMemory(0, n));
                        need -= n;
                    }
                }
            }
            finally
            {
                p.StandardInput.Close();
            }
            await p.WaitForExitAsync();
            if (p.ExitCode != 0)
                throw new Exception(await er);
        }
        string movie = Combine(
            dir,
            options.V("format") == "mov" ? "recording.mov" : "recording.mp4"
        );
        await Mix(video, movie, options);
        var res = await Probe(movie);
        if (res["format"].D("duration") <= 0)
            throw new Exception("Empty output");
        options["duration"] = res["format"].D("duration");
        options["version"] = 1;
        options["platform"] = "Windows";
        Write(Combine(dir, "project.json"), options);
        File.Delete(pending);
        foreach (var path in trash)
            try
            {
                File.Delete(path);
            }
            catch (Exception e)
            {
                Log(e.Message);
            }
        return movie;
    }

    async Task Recover()
    {
        var pending = Directory
            .GetDirectories(Output, "*.cuecast")
            .Where(d =>
                File.Exists(Combine(d, "pending.json"))
                && !File.Exists(Combine(d, "project.json"))
                && Directory.GetFiles(d, "*.mkv").Length > 0
            )
            .ToArray();
        if (pending.Length == 0)
            return;
        Status("processing");
        foreach (var d in pending)
            try
            {
                await Finish(d);
                Emit("notice", "Recovered " + GetFileName(d));
            }
            catch (Exception ex)
            {
                Log(ex);
                Emit("notice", "Recovery files kept at " + d);
            }
        Ready();
    }

    Dictionary<int, CancellationTokenSource> jobs = new();
    int counter;

    int Export(JsonNode a)
    {
        int id = ++counter;
        var cancel = new CancellationTokenSource();
        jobs[id] = cancel;
        string file = Video(a.V("path")),
            dest = GetFullPath(a.V("dest"));
        async Task Work()
        {
            string error = null;
            bool cancelled = false;
            try
            {
                if (
                    dest.Equals(file, StringComparison.OrdinalIgnoreCase)
                    || !new[] { ".mp4", ".mov" }.Contains(GetExtension(dest).ToLowerInvariant())
                )
                    throw new Exception("Choose a different MP4 or MOV file.");
                await Mix(
                    file,
                    dest,
                    a,
                    a.V("preset"),
                    a.B("hevc"),
                    cancel.Token,
                    v => Emit("export-progress", new { id, progress = v })
                );
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Log(ex);
            }
            finally
            {
                jobs.Remove(id);
                cancel.Dispose();
                Emit(
                    "export-done",
                    new
                    {
                        id,
                        error,
                        cancelled,
                        path = Slash(dest),
                    }
                );
            }
        }
        _ = Work();
        return id;
    }
}
