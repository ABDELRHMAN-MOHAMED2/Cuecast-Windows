using System.Text.RegularExpressions;

partial class Host
{
    JsonArray courses;
    string catalog = Combine(Data, "courses.json");
    Dictionary<string, CancellationTokenSource> lessons = new();

    static string Clean(string name)
    {
        string t = string.Concat(name.Select(c => GetInvalidFileNameChars().Contains(c) ? '_' : c))
            .Trim()
            .TrimEnd('.');
        return t == "" ? "Lesson" : t[..Math.Min(90, t.Length)];
    }

    void LoadCourses()
    {
        courses = File.Exists(catalog) ? Read(catalog).AsArray() : new JsonArray();
        LoadDrive();
        foreach (var c in courses)
        foreach (var t in c["tutorials"].AsArray())
            if (t.V("status") is "exporting" or "waiting" or "uploading")
            {
                t["status"] = "failed";
                t["error"] = "Interrupted. Press Retry to resume.";
            }
    }

    object CourseState()
    {
        foreach (var c in courses)
            c["uploads"] = tokens.ContainsKey(c["folder"].V("account"));
        return new
        {
            configured = client != null,
            built_in = false,
            accounts = tokens.Select(t => t.Key).ToArray(),
            expired = expired.ToArray(),
            courses,
        };
    }

    void CoursesChanged()
    {
        Write(catalog, courses);
        Emit("courses-changed", CourseState());
    }

    JsonNode FindCourse(string id) =>
        courses.FirstOrDefault(c => c.V("id") == id) ?? throw new Exception("Course not found.");

    async Task<object> Course(string cmd, JsonNode a)
    {
        if (cmd == "courses_state")
            return CourseState();
        if (cmd == "course_save")
        {
            JsonNode obj;
            if (a.V("id") == "")
            {
                obj = Node(new { id = Id(), tutorials = new JsonArray() });
                courses.Add(obj);
            }
            else
                obj = FindCourse(a.V("id"));
            obj["name"] = a.V("name");
            obj["folder"] = a["folder"]?.DeepClone();
            CoursesChanged();
            return obj.V("id");
        }
        if (cmd == "course_delete")
        {
            var entry = FindCourse(a.V("id"));
            foreach (var l in entry["tutorials"].AsArray())
                lessons.GetValueOrDefault(l.V("id"))?.Cancel();
            courses.Remove(entry);
            CoursesChanged();
            return null;
        }
        if (cmd == "course_cancel")
        {
            lessons.GetValueOrDefault(a.V("tutorial"))?.Cancel();
            return null;
        }
        if (cmd == "course_add_tutorial")
        {
            var x = a["args"];
            var c = FindCourse(x.V("course"));
            var folder = Combine(Root, "Courses", Clean(c.V("name")) + " - " + c.V("id")[..6]);
            Directory.CreateDirectory(folder);
            string key = Id(),
                dest = Combine(folder, Clean(x.V("name")) + " - " + key[..6] + ".mp4");
            var item = Node(
                new
                {
                    id = key,
                    name = x.V("name"),
                    source = Video(x.V("path")),
                    path = dest,
                    preset = x.V("preset"),
                    status = "exporting",
                    size = 0,
                }
            );
            c["tutorials"].AsArray().Add(item);
            _ = RunLesson(c, item);
            return null;
        }
        if (cmd is "course_open" or "course_reveal" or "course_retry" or "course_remove_tutorial")
        {
            var c = FindCourse(a.V("course"));
            var list = c["tutorials"].AsArray();
            var item = list.FirstOrDefault(t => t.V("id") == a.V("tutorial"));
            if (cmd == "course_open")
            {
                if (item == null)
                    Open(
                        "https://drive.google.com/drive/folders/"
                            + Uri.EscapeDataString(c["folder"].V("id"))
                    );
                else
                    Open(
                        "https://drive.google.com/file/d/"
                            + Uri.EscapeDataString(item.V("remote"))
                            + "/view"
                    );
            }
            else if (cmd == "course_reveal")
                Reveal(item.V("path"));
            else if (cmd == "course_retry")
                _ = RunLesson(c, item);
            else
            {
                list.Remove(item);
                CoursesChanged();
            }
            return null;
        }
        return await DriveAction(cmd, a);
    }

    SemaphoreSlim queue = new(1);

    async Task RunLesson(JsonNode course, JsonNode t)
    {
        string tutorial = t.V("id");
        if (lessons.ContainsKey(tutorial))
            return;
        using var cancel = new CancellationTokenSource();
        lessons[tutorial] = cancel;
        var ct = cancel.Token;
        var folder = course["folder"]?.DeepClone();
        string dest = t.V("path"),
            name = t.V("name");
        void Progress(double progress) => Emit("course-progress", new { tutorial, progress });
        try
        {
            if (!File.Exists(dest))
            {
                t["status"] = "exporting";
                CoursesChanged();
                var source = Video(t.V("source"));
                await Mix(
                    source,
                    dest,
                    Read(Combine(GetDirectoryName(source), "project.json")),
                    t.V("preset"),
                    false,
                    ct,
                    Progress
                );
            }
            t["size"] = new FileInfo(dest).Length;
            if (folder != null && tokens.ContainsKey(folder.V("account")))
            {
                t["status"] = "waiting";
                CoursesChanged();
                await queue.WaitAsync(ct);
                try
                {
                    t["status"] = "uploading";
                    CoursesChanged();
                    t["remote"] = await Upload(folder, t, Progress, ct);
                    t["status"] = "done";
                    Emit("course-uploaded", new { name });
                }
                finally
                {
                    queue.Release();
                }
            }
            else
            {
                t["status"] = "saved";
                Emit("course-saved", new { name });
            }
        }
        catch (Exception e)
        {
            t["status"] = "failed";
            t["error"] = e is OperationCanceledException ? "Cancelled" : e.Message;
            Log("Course " + t.V("error"));
        }
        finally
        {
            lessons.Remove(tutorial);
            CoursesChanged();
        }
    }
}
