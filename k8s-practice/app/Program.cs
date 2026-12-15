using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpClient("probe", c => c.Timeout = TimeSpan.FromSeconds(5));
builder.Services.AddHttpClient("github", c =>
{
    c.BaseAddress = new Uri("https://api.github.com/");
    c.Timeout = TimeSpan.FromSeconds(5);
    // GitHub API rejects requests without a User-Agent
    c.DefaultRequestHeaders.UserAgent.ParseAdd("k8s-demo-app");
});
var app = builder.Build();

string Env(string name) => Environment.GetEnvironmentVariable(name) ?? "-";
static string H(string? s) => WebUtility.HtmlEncode(s ?? "");
static bool IsSha(string s) => Regex.IsMatch(s, "^[0-9a-f]{7,40}$");

// Same repo / branch / path that Argo CD deploys from; set in appsettings.json, env vars of the same name override
var gitRepo = app.Configuration["GIT_REPO"];
var gitBranch = app.Configuration["GIT_BRANCH"];
var gitPath = app.Configuration["GIT_PATH"];

// Kubelet mounts the Pod's namespace here; the file is missing outside K8s
const string NsFile = "/var/run/secrets/kubernetes.io/serviceaccount/namespace";
var podNamespace = File.Exists(NsFile) ? File.ReadAllText(NsFile).Trim() : null;

// Services from k8s/ and helm-chart/, grouped like docs/minikube.md "Pod Connection"
(string Name, string Ns)[] services = [("po1-svc", "ns1"), ("deploy1-svc", "ns1"), ("po2-svc", "ns2"), ("deploy2-svc", "ns2")];
var sameNs = services.Where(s => s.Ns == podNamespace).ToArray();
var crossNs = services.Where(s => s.Ns != podNamespace).ToArray();
string ShortUrl((string Name, string Ns) s) => s.Ns == podNamespace ? $"http://{s.Name}" : $"http://{s.Name}.{s.Ns}";

(string Title, string Hint, (string Url, int N)[] Targets)[] probeGroups =
[
    ("Same Namespace", "<service>", [.. sameNs.Select(s => ($"http://{s.Name}", 1))]),
    ("Cross Namespace", "<service>.<namespace>", [.. crossNs.Select(s => ($"http://{s.Name}.{s.Ns}", 1))]),
    ("Full DNS Name", "<service>.<namespace>.svc.cluster.local", [.. crossNs.Select(s => ($"http://{s.Name}.{s.Ns}.svc.cluster.local", 1))]),
    ("Load Balancing", "in-cluster via Service, 6 requests", [.. services.Where(s => s.Name.StartsWith("deploy")).Select(s => (ShortUrl(s), 6))]),
];

// Copy of docs/_src/Minikube-Practice.drawio.svg, inlined as a data URI: any extra path under /po1 is rewritten to "/" by the Ingress
using var svgStream = typeof(PageInfo).Assembly.GetManifestResourceStream("practice.svg")!;
var svgText = new StreamReader(svgStream).ReadToEnd();
// draw.io exports adaptive light-dark() colors: switch the root to dark mode, drop its white background, match fills to the card
svgText = new Regex("<svg([^>]*?) style=\"[^\"]*\"").Replace(svgText, "<svg$1 style=\"color-scheme: dark;\"", 1)
    .Replace("rgb(18, 18, 18)", "rgb(11, 17, 32)");
var practiceSvg = Convert.ToBase64String(Encoding.UTF8.GetBytes(svgText));

// MESSAGE / CONFIG_REVISION come from the Pod spec, USERNAME / PASSWORD from ConfigMap / Secret, APP_VERSION from the image build
PageInfo Info(HttpContext ctx)
{
    var ip = ctx.Connection.LocalIpAddress;
    if (ip is { IsIPv4MappedToIPv6: true }) ip = ip.MapToIPv4();

    return new PageInfo(
        Server: $"{ip}:{ctx.Connection.LocalPort} ({ctx.Request.Host.Host})",
        Pod: Environment.MachineName,
        Message: Env("MESSAGE"),
        Username: Env("USERNAME"),
        Password: Env("PASSWORD"),
        ImageVersion: Env("APP_VERSION"),
        ConfigRevision: Env("CONFIG_REVISION"));
}

string RenderText(PageInfo p, string? url, int times, string? probe)
{
    var sb = new StringBuilder();
    sb.AppendLine($"Server: {p.Server}");
    sb.AppendLine($"Pod: {p.Pod}");
    sb.AppendLine($"Message: {p.Message}");
    sb.AppendLine($"Username: {p.Username}");
    sb.AppendLine($"Password: {p.Password}");
    sb.AppendLine($"Image Version: {p.ImageVersion}");
    sb.AppendLine($"Config Revision: {p.ConfigRevision}");

    if (probe is not null)
    {
        sb.AppendLine().AppendLine();
        sb.AppendLine($"Response from {url}{(times > 1 ? $" x{times}" : "")}...").AppendLine();
        sb.Append(probe);
    }
    return sb.ToString();
}

// Unauthenticated GitHub API allows 60 requests/hour per IP, so results are cached
GitStatus? gitCache = null;
var gitCachedAt = DateTime.MinValue;
var gitLock = new SemaphoreSlim(1, 1);

async Task<GitStatus> GetGitStatus(IHttpClientFactory factory, string deployed)
{
    await gitLock.WaitAsync();
    try
    {
        if (gitCache is null || DateTime.UtcNow - gitCachedAt > TimeSpan.FromSeconds(60))
        {
            gitCache = await FetchGitStatus(factory.CreateClient("github"), deployed);
            gitCachedAt = DateTime.UtcNow;
        }
        return gitCache;
    }
    finally
    {
        gitLock.Release();
    }
}

async Task<GitStatus> FetchGitStatus(HttpClient gh, string deployed)
{
    try
    {
        using var list = JsonDocument.Parse(await gh.GetStringAsync(
            $"repos/{gitRepo}/commits?sha={gitBranch}&path={gitPath}&per_page=10"));
        var commits = list.RootElement.EnumerateArray().Select(c => new Commit(
            c.GetProperty("sha").GetString()!,
            c.GetProperty("commit").GetProperty("message").GetString()!.Split('\n')[0],
            c.GetProperty("commit").GetProperty("committer").GetProperty("date").GetDateTimeOffset())).ToArray();

        if (!IsSha(deployed)) return new GitStatus(commits, null, 0, null, null);

        // base = deployed, head = branch: "identical" means in sync, "ahead" means the branch has newer commits
        using var cmp = JsonDocument.Parse(await gh.GetStringAsync($"repos/{gitRepo}/compare/{deployed}...{gitBranch}"));
        var root = cmp.RootElement;
        return new GitStatus(commits,
            root.GetProperty("status").GetString(),
            root.GetProperty("ahead_by").GetInt32(),
            root.GetProperty("base_commit").GetProperty("commit").GetProperty("committer").GetProperty("date").GetDateTimeOffset(),
            null);
    }
    catch (Exception ex)
    {
        return new GitStatus([], null, 0, null, ex.Message);
    }
}

// Text is already HTML-safe (no raw quotes), so it can go into both element content and attributes
(string Cls, string Text, string Hint) DeployStatus(PageInfo p, GitStatus g)
{
    var branch = H(gitBranch);
    var repo = H(gitRepo);
    return g switch
    {
        _ when !IsSha(p.ConfigRevision) => ("", $"Config Revision is &quot;{H(p.ConfigRevision)}&quot;: not deployed by Argo CD",
            "Argo CD sets Config Revision to the Git commit it synced. This Pod was deployed by kubectl or Helm, so there is no commit to compare with."),
        { Error: not null } => ("warn", $"Cannot reach GitHub: {H(g.Error)}",
            $"Check that {repo} is public and pushed, GIT_REPO / GIT_BRANCH / GIT_PATH are correct, and the Pod can reach the internet. The GitHub API also allows only 60 requests per hour per IP."),
        { CompareStatus: "identical" } => ("ok", $"In sync with {branch} ({H(p.ConfigRevision)})",
            $"The running config is the latest commit on {branch}."),
        { CompareStatus: "ahead" } => ("warn", $"{g.AheadBy} commit(s) behind {branch}: rolled back or not synced yet",
            $"{branch} has newer commits than what is running. Wait for Argo CD to sync (or click Sync), unless this is an intentional rollback."),
        _ => ("warn", $"{H(p.ConfigRevision)} is not on {branch}",
            $"The deployed commit is not in the history of {branch}. Check that GIT_BRANCH matches the Argo CD targetRevision, or the history was rewritten by a force push."),
    };
}

string RenderGit(PageInfo p, GitStatus g, (string Cls, string Text, string Hint) status)
{
    var branch = H(gitBranch);
    var (cls, text, hint) = status;

    // Newest listed commit not newer than the deployed one = the chart/app content running now
    var deployedRow = g.DeployedDate is { } d ? Array.FindIndex(g.Commits, c => c.Date <= d) : -1;

    var rows = string.Concat(g.Commits.Select((c, i) =>
    {
        var tags = (i == 0 ? """<span class="tag">latest</span>""" : "")
            + (i == deployedRow ? """<span class="tag">deployed</span>""" : "")
            + (IsSha(p.ImageVersion) && c.Sha.StartsWith(p.ImageVersion) ? """<span class="tag">image</span>""" : "");
        return $"""
            <li class="{(i == deployedRow ? "deployed" : "")}">
              <a href="https://github.com/{H(gitRepo)}/commit/{c.Sha}" target="_blank" rel="noopener">{c.Sha[..7]}</a>
              <span class="msg">{H(c.Message)}</span>{tags}
              <span class="date">{c.Date:yyyy-MM-dd HH:mm}</span>
            </li>
            """;
    }));

    return $"""
        <h2>Git History <small>{H(gitPath)} @ {branch}</small></h2>
        <div class="banner {cls}">{text}<p class="hint">{hint}</p></div>
        <ol class="commits">{rows}</ol>
        """;
}

string RenderHtml(PageInfo p, GitStatus git, string? url, int times, string? probe)
{
    var status = DeployStatus(p, git);
    var accent = status.Cls switch { "ok" => "#4ade80", "warn" => "#facc15", _ => "#60a5fa" };

    string Link((string Url, int N) t) =>
        $"""<a class="target{(t.Url == url && t.N == times ? " active" : "")}" href="?url={Uri.EscapeDataString(t.Url)}{(t.N > 1 ? $"&amp;n={t.N}" : "")}">{H(t.Url)}{(t.N > 1 ? $" &times;{t.N}" : "")}</a>""";
    var targetGroups = string.Concat(probeGroups.Where(g => g.Targets.Length > 0).Select(g =>
        $"""<h3>{H(g.Title)}<small>{H(g.Hint)}</small></h3><div class="targets">{string.Concat(g.Targets.Select(Link))}</div>"""));

    // Ingress paths match the Pod / Deployment names, e.g. /deploy1 -> deploy1-svc; Deployment Pods are named deploy1-<hash>
    var navLinks = string.Concat(services.Select(s => s.Name[..^"-svc".Length]).Select(n =>
        $"""<a class="target{(p.Pod == n || p.Pod.StartsWith(n + "-") ? " active" : "")}" href="/{n}">/{n}</a>"""));

    var probeHtml = probe is null
        ? """<h2>Response</h2><pre class="empty">Pick a target above or enter a URL to probe it from this Pod.</pre>"""
        : $"""<h2>Response from <code>{H(url)}</code>{(times > 1 ? $" &times;{times}" : "")}</h2><pre>{H(probe)}</pre>""";

    return $$"""
        <!DOCTYPE html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>{{H(p.Pod)}}</title>
        <style>
          :root { --accent: {{accent}}; --mono: ui-monospace, SFMono-Regular, Menlo, monospace; }
          * { box-sizing: border-box; }
          body { margin: 0; height: 100vh; display: grid; place-items: center; padding: 16px;
                 font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", sans-serif;
                 background: radial-gradient(circle at top, #1e293b, #0b1120); color: #e2e8f0; }
          main { width: min(1280px, 100%); height: 100%; display: grid; grid-template-columns: minmax(0, 5fr) minmax(0, 6fr); gap: 32px;
                 background: #111827; border: 1px solid #1f2937;
                 border-top: 4px solid var(--accent); border-radius: 16px; padding: 24px 28px;
                 box-shadow: 0 24px 60px rgb(0 0 0 / .45); }
          .col { display: flex; flex-direction: column; min-height: 0; }
          .col > h2:first-child { margin-top: 0; }
          @media (max-width: 900px) { body { height: auto; } main { height: auto; grid-template-columns: 1fr; } }
          h1 { margin: 0 0 4px; font-size: 1.4rem; }
          .pod { color: var(--accent); font-family: var(--mono); font-size: .9rem; }
          .chips { display: flex; flex-wrap: wrap; gap: 8px; margin: 14px 0 16px; }
          .chip { background: #1f2937; border-radius: 999px; padding: 6px 14px; font-size: .85rem; color: #94a3b8; }
          .chip b { margin-left: 8px; color: var(--accent); font-family: var(--mono); }
          .dot { display: inline-block; width: 8px; height: 8px; margin-left: 8px; border-radius: 50%; background: var(--accent); }
          dl { display: grid; grid-template-columns: max-content 1fr; gap: 8px 24px; margin: 0; }
          dt { color: #94a3b8; }
          dd { margin: 0; font-family: var(--mono); word-break: break-all; }
          form { display: flex; gap: 8px; margin-top: 14px; }
          input { flex: 1; padding: 8px 12px; border: 1px solid #334155; border-radius: 8px;
                  background: #0b1120; color: inherit; font: inherit; font-family: var(--mono); }
          input:focus { outline: 2px solid var(--accent); border-color: transparent; }
          button { padding: 8px 20px; border: 0; border-radius: 8px; background: var(--accent);
                   color: #0b1120; font-weight: 600; cursor: pointer; }
          h2 { margin: 20px 0 8px; font-size: .95rem; font-weight: 500; color: #94a3b8; }
          h3 { margin: 10px 0 6px; font-size: .8rem; font-weight: 500; color: #64748b; }
          .targets { display: flex; flex-wrap: wrap; gap: 6px; }
          nav.targets { margin-bottom: 16px; }
          .target { padding: 5px 10px; border: 1px solid #334155; border-radius: 8px; color: inherit;
                    text-decoration: none; font-family: var(--mono); font-size: .8rem; }
          .target:hover, .target.active { border-color: var(--accent); color: var(--accent); }
          h2 small, h3 small { margin-left: 8px; color: #64748b; font-family: var(--mono); font-size: .75rem; }
          .banner { padding: 10px 14px; border-radius: 8px; background: #1f2937; font-size: .9rem; }
          .banner.ok { background: rgb(34 197 94 / .12); color: #4ade80; }
          .banner.warn { background: rgb(234 179 8 / .12); color: #facc15; }
          .banner .hint { margin: 6px 0 0; color: #94a3b8; font-size: .8rem; }
          .commits { list-style: none; margin: 8px 0 0; padding: 0; flex: 0 1 auto; min-height: 64px; overflow: auto; }
          .commits li { display: flex; align-items: baseline; gap: 10px; padding: 6px 10px; border-radius: 8px; font-size: .85rem; }
          .commits li.deployed { background: #1f2937; outline: 1px solid var(--accent); }
          .commits a { color: var(--accent); font-family: var(--mono); text-decoration: none; }
          .commits .msg { flex: 1; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
          .commits .date { color: #64748b; font-family: var(--mono); font-size: .8rem; }
          .tag { padding: 2px 8px; border-radius: 999px; background: var(--accent); color: #0b1120; font-size: .7rem; font-weight: 600; }
          pre { margin: 0; padding: 14px 16px; background: #0b1120; border-radius: 8px; flex: 1; min-height: 0; overflow: auto;
                white-space: pre-wrap; word-break: break-all; font-family: var(--mono); font-size: .85rem; }
          pre.empty { color: #64748b; }
          .diagram { flex: 1 1 0; min-height: 160px; margin-top: 16px; padding: 12px; object-fit: contain; object-position: center;
                     background: #0b1120; border: 1px solid #1f2937; border-radius: 12px; }
          @media (max-width: 900px) { .diagram { flex: none; width: 100%; max-width: 560px; } }
        </style>
        </head>
        <body>
          <main>
            <div class="col">
              <nav class="targets">{{navLinks}}</nav>
              <h1>{{H(p.Message)}}</h1>
              <div class="pod">{{H(podNamespace ?? "local")}} / {{H(p.Pod)}}</div>
              <div class="chips">
                <span class="chip">Image Version<b>{{H(p.ImageVersion)}}</b></span>
                <span class="chip">Config Revision<b>{{H(p.ConfigRevision)}}</b><span class="dot" title="{{status.Text}}"></span></span>
              </div>
              <dl>
                <dt>Server</dt><dd>{{H(p.Server)}}</dd>
                <dt>Username</dt><dd>{{H(p.Username)}}</dd>
                <dt>Password</dt><dd>{{H(p.Password)}}</dd>
              </dl>
              {{RenderGit(p, git, status)}}
              <img class="diagram" src="data:image/svg+xml;base64,{{practiceSvg}}" alt="Practice resources in two namespaces">
            </div>
            <div class="col">
              <h2>Connection Test</h2>
              {{targetGroups}}
              <form method="get">
                <input name="url" placeholder="http://deploy2-svc.ns2" value="{{H(url)}}">
                <button type="submit">Probe</button>
              </form>
              {{probeHtml}}
            </div>
          </main>
        </body>
        </html>
        """;
}

// ?url= makes this pod call another address to test in-cluster connectivity (demo only: fetches any URL)
// ?n= repeats the call and keeps only each Server line, to show load balancing
app.MapGet("/", async (HttpContext ctx, string? url, int? n, IHttpClientFactory httpClientFactory) =>
{
    var times = Math.Clamp(n ?? 1, 1, 10);
    string? probe = null;
    if (!string.IsNullOrWhiteSpace(url))
    {
        var client = httpClientFactory.CreateClient("probe");
        var results = new List<string>();
        for (var i = 0; i < times; i++)
        {
            string body;
            try
            {
                // kube-proxy picks a Pod per connection, so a reused connection would always hit the same Pod
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.ConnectionClose = true;
                var response = await client.SendAsync(request);
                body = await response.Content.ReadAsStringAsync();
            }
            catch (Exception ex)
            {
                body = $"Failed to reach {url}: {ex.Message}";
            }
            results.Add(times == 1 ? body : body.Split('\n')[0]);
        }
        probe = string.Join("\n", results);
    }

    // Browsers get the HTML page, curl keeps the plain-text output
    var info = Info(ctx);
    return ctx.Request.Headers.Accept.ToString().Contains("text/html")
        ? Results.Content(RenderHtml(info, await GetGitStatus(httpClientFactory, info.ConfigRevision), url, times, probe), "text/html; charset=utf-8")
        : Results.Text(RenderText(info, url, times, probe), "text/plain; charset=utf-8");
});

app.Run();

record PageInfo(string Server, string Pod, string Message, string Username, string Password, string ImageVersion, string ConfigRevision);
record Commit(string Sha, string Message, DateTimeOffset Date);
record GitStatus(Commit[] Commits, string? CompareStatus, int AheadBy, DateTimeOffset? DeployedDate, string? Error);
