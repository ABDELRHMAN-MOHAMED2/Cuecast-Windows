using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Web;

partial class Host
{
    static readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromMinutes(4),
    };
    JsonNode client;
    JsonObject tokens = new();
    HashSet<string> expired = new();
    CancellationTokenSource signin;
    string authFile = Combine(Data, "Drive.bin");

    static string Esc(string s) => Uri.EscapeDataString(s);

    static byte[] Seal(string s) =>
        ProtectedData.Protect(Encoding.UTF8.GetBytes(s), null, DataProtectionScope.CurrentUser);

    static string Unseal(string path) =>
        Encoding.UTF8.GetString(
            ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser)
        );

    void LoadDrive()
    {
        if (!File.Exists(authFile))
            return;
        try
        {
            var v = JsonNode.Parse(Unseal(authFile));
            tokens = v["tokens"].AsObject();
            client = v["client"];
        }
        catch
        {
            notices.Add("Please reconnect Google Drive in Courses.");
        }
    }

    void StoreDrive()
    {
        File.WriteAllBytes(
            authFile + ".tmp",
            Seal(JsonSerializer.Serialize(new { client, tokens }))
        );
        File.Move(authFile + ".tmp", authFile, true);
        CoursesChanged();
    }

    static async Task<JsonNode> Result(HttpResponseMessage res, CancellationToken ct)
    {
        if (!res.IsSuccessStatusCode)
            throw new Exception(
                "Google Drive request failed ("
                    + (int)res.StatusCode
                    + "). Check your connection, account and Drive API setup."
            );
        return JsonNode.Parse(await res.Content.ReadAsStringAsync(ct));
    }

    async Task<JsonNode> Token(Dictionary<string, string> data, CancellationToken ct)
    {
        data["client_id"] = client.V("client_id");
        data["client_secret"] = client.V("client_secret");
        using var res = await http.PostAsync(
            "https://oauth2.googleapis.com/token",
            new FormUrlEncodedContent(data),
            ct
        );
        return await Result(res, ct);
    }

    async Task<string> Access(string account, CancellationToken ct)
    {
        if (!tokens.ContainsKey(account))
            throw new Exception("Sign in to Google Drive again.");
        try
        {
            var r = await Token(
                new() { ["grant_type"] = "refresh_token", ["refresh_token"] = tokens.V(account) },
                ct
            );
            expired.Remove(account);
            return r.V("access_token");
        }
        catch (Exception e) when (e.Message.Contains("(400)"))
        {
            expired.Add(account);
            CoursesChanged();
            throw new Exception("Please reconnect Google Drive.");
        }
    }

    static HttpRequestMessage Google(
        HttpMethod method,
        string url,
        string access,
        object body = null
    )
    {
        var r = new HttpRequestMessage(method, url);
        r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        if (body != null)
            r.Content = JsonContent.Create(body);
        return r;
    }

    static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    async Task<string> SignIn()
    {
        if (client == null)
            throw new Exception("Import a Desktop app JSON file first.");
        using var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        signin = cancel;
        var ct = cancel.Token;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var redirect = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/";
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        string challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
            nonce = Id();
        try
        {
            Open(
                "https://accounts.google.com/o/oauth2/v2/auth?response_type=code&access_type=offline&prompt=consent&scope="
                    + Esc("https://www.googleapis.com/auth/drive.file")
                    + "&redirect_uri="
                    + Esc(redirect)
                    + "&state="
                    + nonce
                    + "&code_challenge_method=S256&code_challenge="
                    + challenge
                    + "&client_id="
                    + Esc(client.V("client_id"))
            );
            string code = null;
            while (code == null)
            {
                using var socket = await listener.AcceptTcpClientAsync(ct);
                var stream = socket.GetStream();
                using var reader = new StreamReader(stream);
                string line = await reader.ReadLineAsync(ct);
                if (line == null || !line.StartsWith("GET /?"))
                    continue;
                var q = HttpUtility.ParseQueryString(line.Split(' ')[1][2..]);
                if (q["state"] != nonce)
                    continue;
                code = q["code"];
                await stream.WriteAsync(
                    Encoding.ASCII.GetBytes(
                        "HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nConnection: close\r\n\r\nReturn to Cuecast. You can close this tab."
                    ),
                    ct
                );
                if (string.IsNullOrEmpty(code))
                    throw new Exception("cancelled");
            }
            var result = await Token(
                new()
                {
                    ["code"] = code,
                    ["code_verifier"] = verifier,
                    ["grant_type"] = "authorization_code",
                    ["redirect_uri"] = redirect,
                },
                ct
            );
            using var request = Google(
                HttpMethod.Get,
                "https://www.googleapis.com/drive/v3/about?fields=user(emailAddress)",
                result.V("access_token")
            );
            using var response = await http.SendAsync(request, ct);
            var account = (await Result(response, ct))["user"].V("emailAddress");
            if (account == "" || result.V("refresh_token") == "")
                throw new Exception("Google did not provide offline access.");
            tokens[account] = result.V("refresh_token");
            expired.Remove(account);
            StoreDrive();
            return account;
        }
        catch (OperationCanceledException)
        {
            throw new Exception("cancelled");
        }
        finally
        {
            signin = null;
        }
    }

    async Task<object> DriveAction(string cmd, JsonNode a)
    {
        switch (cmd)
        {
            case "course_pick_cancel":
                signin?.Cancel();
                return null;
            case "course_open_setup":
                Open(
                    "https://console.cloud.google.com/"
                        + (
                            a.V("page") switch
                            {
                                "client" => "apis/credentials",
                                "consent" => "auth/overview",
                                _ => "apis/library/drive.googleapis.com",
                            }
                        )
                );
                return null;
            case "course_import_client":
                var o = Read(a.V("path"))?["installed"];
                if (
                    o == null
                    || !o.V("client_id").EndsWith(".apps.googleusercontent.com")
                    || o.V("client_secret") == ""
                )
                    throw new Exception("Choose a Desktop app OAuth client JSON file.");
                if (lessons.Count > 0)
                    throw new Exception("Wait for current exports to finish.");
                client = o;
                tokens.Clear();
                StoreDrive();
                return null;
            case "course_sign_in":
                return await SignIn();
            case "course_disconnect":
                var acc = a.V("account");
                foreach (var c in courses.Where(c => c["folder"].V("account") == acc))
                foreach (var t in c["tutorials"].AsArray())
                    lessons.GetValueOrDefault(t.V("id"))?.Cancel();
                tokens.Remove(acc);
                expired.Remove(acc);
                StoreDrive();
                return null;
            case "course_pick_folder":
                return await PickFolder(a.V("account"));
            default:
                throw new Exception("Unknown course action.");
        }
    }

    async Task<object> PickFolder(string account)
    {
        if (tokens.Count == 0)
            account = await SignIn();
        if (!tokens.ContainsKey(account))
            account = tokens.First().Key;
        using var picker = new Form
        {
            Text = "Cuecast · Google Drive",
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(475, 228),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
        };
        var accounts = new ComboBox
        {
            Left = 18,
            Top = 24,
            Width = 434,
            DropDownStyle = ComboBoxStyle.DropDownList,
        };
        accounts.Items.AddRange(tokens.Select(t => t.Key).ToArray());
        accounts.SelectedItem = account;
        var folders = new ComboBox
        {
            Left = 18,
            Top = 104,
            Width = 434,
            DropDownStyle = ComboBoxStyle.DropDown,
        };
        var msg = new Label
        {
            Left = 18,
            Top = 62,
            Width = 432,
            Height = 42,
            Text = "Select a Cuecast folder or enter a new folder name.",
        };
        var choose = new Button
        {
            Text = "Select / Create",
            DialogResult = DialogResult.OK,
            Left = 300,
            Top = 164,
            Width = 152,
            Height = 38,
        };
        picker.Controls.AddRange([accounts, folders, msg, choose]);
        picker.AcceptButton = choose;
        JsonArray available = null;
        async void RefreshList(object sender, EventArgs e)
        {
            account = accounts.Text;
            accounts.Enabled = choose.Enabled = false;
            folders.Items.Clear();
            folders.Text = "";
            try
            {
                string access = await Access(account, default);
                using var req = Google(
                    HttpMethod.Get,
                    "https://www.googleapis.com/drive/v3/files?pageSize=1000&fields=files(id,name)&q="
                        + Esc("trashed=false and mimeType='application/vnd.google-apps.folder'"),
                    access
                );
                using var res = await http.SendAsync(req);
                available = (await Result(res, default))["files"].AsArray();
                if (picker.IsDisposed)
                    return;
                folders.Items.AddRange(available.Select(x => x.V("name")).ToArray());
                choose.Enabled = true;
                msg.Text =
                    "Select an accessible folder or type a new name to create it in My Drive.";
            }
            catch (Exception ex)
            {
                if (!picker.IsDisposed)
                    msg.Text = ex.Message;
            }
            finally
            {
                if (!picker.IsDisposed)
                    accounts.Enabled = true;
            }
        }
        accounts.SelectedIndexChanged += RefreshList;
        picker.Shown += RefreshList;
        if (picker.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(folders.Text))
            throw new Exception("cancelled");
        string name = folders.Text.Trim();
        JsonNode selected =
            folders.SelectedIndex >= 0
                ? available[folders.SelectedIndex]
                : available.FirstOrDefault(x => x.V("name") == name);
        if (selected == null)
        {
            string token = await Access(account, default);
            using var req = Google(
                HttpMethod.Post,
                "https://www.googleapis.com/drive/v3/files?fields=id,name",
                token,
                new { name, mimeType = "application/vnd.google-apps.folder" }
            );
            using var res = await http.SendAsync(req);
            selected = await Result(res, default);
        }
        return new
        {
            id = selected.V("id"),
            name,
            account,
        };
    }

    static long Next(HttpResponseMessage r) =>
        r.Headers.TryGetValues("Range", out var values)
        && long.TryParse(values.First().Split('-').Last(), out var n)
            ? n + 1
            : 0;

    async Task<string> Upload(
        JsonNode folder,
        JsonNode item,
        Action<double> progress,
        CancellationToken ct
    )
    {
        var account = folder.V("account");
        var token = await Access(account, ct);
        var file = item.V("path");
        var resume = Combine(Data, item.V("id") + ".upload");
        using var fs = File.OpenRead(file);
        string url = null;
        long offset = 0;
        string key = account + "/" + folder.V("id") + "/" + fs.Length;
        if (File.Exists(resume))
        {
            var data = JsonNode.Parse(Unseal(resume));
            if (data.V("key") == key)
            {
                url = data.V("url");
                using var q = Google(HttpMethod.Put, url, token);
                q.Content = new ByteArrayContent([]);
                q.Content.Headers.ContentRange = new ContentRangeHeaderValue(fs.Length);
                using var res = await http.SendAsync(q, ct);
                if ((int)res.StatusCode == 308)
                    offset = Next(res);
                else if (res.IsSuccessStatusCode)
                {
                    File.Delete(resume);
                    return (await Result(res, ct)).V("id");
                }
                else if ((int)res.StatusCode is 404 or 410)
                    url = null;
                else
                    throw new Exception("Could not resume upload. Retry later.");
            }
        }
        if (url == null)
        {
            using var start = Google(
                HttpMethod.Post,
                "https://www.googleapis.com/upload/drive/v3/files?uploadType=resumable&fields=id",
                token,
                new { name = item.V("name") + ".mp4", parents = new[] { folder.V("id") } }
            );
            start.Headers.Add("X-Upload-Content-Type", "video/mp4");
            start.Headers.Add("X-Upload-Content-Length", fs.Length.ToString());
            using var res = await http.SendAsync(start, ct);
            var u = res.Headers.Location;
            if (
                !res.IsSuccessStatusCode
                || u == null
                || u.Scheme != "https"
                || !u.Host.EndsWith(".googleapis.com")
            )
                throw new Exception("Could not open a Drive upload session. Check folder access.");
            url = u.AbsoluteUri;
            File.WriteAllBytes(resume, Seal(JsonSerializer.Serialize(new { key, url })));
        }
        byte[] buffer = new byte[8 * 1024 * 1024];
        while (offset < fs.Length)
        {
            ct.ThrowIfCancellationRequested();
            fs.Position = offset;
            int count = (int)Math.Min(buffer.Length, fs.Length - offset);
            await fs.ReadExactlyAsync(buffer.AsMemory(0, count), ct);
            using var q = Google(HttpMethod.Put, url, token);
            q.Content = new ByteArrayContent(buffer, 0, count);
            q.Content.Headers.ContentType = new MediaTypeHeaderValue("video/mp4");
            q.Content.Headers.ContentRange = new ContentRangeHeaderValue(
                offset,
                offset + count - 1,
                fs.Length
            );
            using var res = await http.SendAsync(q, ct);
            if ((int)res.StatusCode == 308)
            {
                long next = Next(res);
                if (next <= offset)
                    throw new Exception("Upload interrupted. Press Retry.");
                offset = next;
                progress(offset / (double)fs.Length);
                continue;
            }
            var result = await Result(res, ct);
            File.Delete(resume);
            return result.V("id");
        }
        throw new Exception("Check upload in Drive.");
    }
}
