using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

if (args.Length == 0 || args.Contains("--help") || args.Contains("-h"))
{
    PrintUsage();
    return;
}

var options = ParseArgs(args);
if (!options.TryGetValue("owner", out var owner) || string.IsNullOrWhiteSpace(owner) ||
    !options.TryGetValue("repo", out var repo) || string.IsNullOrWhiteSpace(repo))
{
    Console.Error.WriteLine("Error: --owner and --repo are required.");
    PrintUsage();
    Environment.ExitCode = 1;
    return;
}

var token = Environment.GetEnvironmentVariable("GITHUB_TOKEN");
if (string.IsNullOrWhiteSpace(token))
{
    Console.Error.WriteLine("Error: GITHUB_TOKEN environment variable is required.");
    Environment.ExitCode = 1;
    return;
}

using var client = new HttpClient();
client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
client.DefaultRequestHeaders.UserAgent.ParseAdd("RepoGraphqlUpdater/1.0");

var query = """
query($owner:String!, $repo:String!) {
  repository(owner: $owner, name: $repo) {
    nameWithOwner
    description
    stargazerCount
    forkCount
    watchers { totalCount }
    issues(states: OPEN) { totalCount }
    primaryLanguage { name }
    updatedAt
    url
  }
}
""";

var payload = JsonSerializer.Serialize(new
{
    query,
    variables = new { owner, repo }
});

using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.github.com/graphql")
{
    Content = new StringContent(payload, Encoding.UTF8, "application/json")
};

using var response = await client.SendAsync(request);
var responseBody = await response.Content.ReadAsStringAsync();
if (!response.IsSuccessStatusCode)
{
    Console.Error.WriteLine($"GitHub GraphQL request failed: {(int)response.StatusCode} {response.ReasonPhrase}");
    Console.Error.WriteLine(responseBody);
    Environment.ExitCode = 1;
    return;
}

using var json = JsonDocument.Parse(responseBody);
if (json.RootElement.TryGetProperty("errors", out var errorsElement) && errorsElement.ValueKind == JsonValueKind.Array)
{
    Console.Error.WriteLine("GitHub GraphQL returned errors:");
    foreach (var error in errorsElement.EnumerateArray())
    {
        if (error.TryGetProperty("message", out var message))
        {
            Console.Error.WriteLine($"- {message.GetString()}");
        }
    }

    Environment.ExitCode = 1;
    return;
}

if (!json.RootElement.TryGetProperty("data", out var dataElement) ||
    !dataElement.TryGetProperty("repository", out var repositoryElement) ||
    repositoryElement.ValueKind != JsonValueKind.Object)
{
    Console.Error.WriteLine("Error: Could not read repository data from GraphQL response.");
    Environment.ExitCode = 1;
    return;
}

var markdown = BuildMarkdown(repositoryElement);

if (options.TryGetValue("file", out var filePath) && !string.IsNullOrWhiteSpace(filePath))
{
    var startMarker = options.GetValueOrDefault("start") ?? "<!-- repo-stats:start -->";
    var endMarker = options.GetValueOrDefault("end") ?? "<!-- repo-stats:end -->";

    var fullPath = Path.GetFullPath(filePath);
    if (!File.Exists(fullPath))
    {
        Console.Error.WriteLine($"Error: file not found: {fullPath}");
        Environment.ExitCode = 1;
        return;
    }

    var content = await File.ReadAllTextAsync(fullPath);
    var startIndex = content.IndexOf(startMarker, StringComparison.Ordinal);
    var endIndex = content.IndexOf(endMarker, StringComparison.Ordinal);

    if (startIndex < 0 || endIndex < 0 || endIndex < startIndex)
    {
        Console.Error.WriteLine("Error: start/end markers were not found in the target file.");
        Environment.ExitCode = 1;
        return;
    }

    var insertStart = startIndex + startMarker.Length;
    var updated = content[..insertStart]
        + Environment.NewLine
        + markdown
        + Environment.NewLine
        + content[endIndex..];

    await File.WriteAllTextAsync(fullPath, updated);
    Console.WriteLine($"Updated {fullPath}");
}
else
{
    Console.WriteLine(markdown);
}

static string BuildMarkdown(JsonElement repository)
{
    var nameWithOwner = repository.GetProperty("nameWithOwner").GetString() ?? "";
    var description = repository.TryGetProperty("description", out var descElement) && descElement.ValueKind != JsonValueKind.Null
        ? descElement.GetString() ?? ""
        : "";
    var stargazerCount = repository.GetProperty("stargazerCount").GetInt32();
    var forkCount = repository.GetProperty("forkCount").GetInt32();
    var watcherCount = repository.GetProperty("watchers").GetProperty("totalCount").GetInt32();
    var openIssues = repository.GetProperty("issues").GetProperty("totalCount").GetInt32();
    var updatedAt = repository.GetProperty("updatedAt").GetDateTimeOffset().ToString("u");
    var url = repository.GetProperty("url").GetString() ?? "";
    var primaryLanguage = repository.TryGetProperty("primaryLanguage", out var langElement) &&
                          langElement.ValueKind == JsonValueKind.Object &&
                          langElement.TryGetProperty("name", out var langName)
        ? langName.GetString() ?? "N/A"
        : "N/A";

    return $"""
### Repository Stats
- Name: [{nameWithOwner}]({url})
- Description: {description}
- Primary Language: {primaryLanguage}
- Stars: {stargazerCount}
- Forks: {forkCount}
- Watchers: {watcherCount}
- Open Issues: {openIssues}
- Last Updated (UTC): {updatedAt}
""";
}

static Dictionary<string, string> ParseArgs(string[] args)
{
    var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    for (var i = 0; i < args.Length; i++)
    {
        var current = args[i];
        if (!current.StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length)
        {
            continue;
        }

        var key = current[2..];
        var value = args[i + 1];
        if (value.StartsWith("--", StringComparison.Ordinal))
        {
            continue;
        }

        options[key] = value;
        i++;
    }

    return options;
}

static void PrintUsage()
{
    Console.WriteLine("""
Usage:
  dotnet run --project tools/RepoGraphqlUpdater -- --owner <owner> --repo <repo> [--file <path>] [--start <marker>] [--end <marker>]

Environment Variables:
  GITHUB_TOKEN   GitHub token with access to GraphQL API

Notes:
  - Without --file, the tool prints markdown to stdout.
  - With --file, the tool replaces content between markers.
""");
}
