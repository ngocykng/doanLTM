using BilingualVocabApi.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

static void LoadEnvFileIfExists(string startDirectory)
{
    var directory = new DirectoryInfo(startDirectory);
    for (var depth = 0; depth < 8 && directory is not null; depth++, directory = directory.Parent)
    {
        var envPath = Path.Combine(directory.FullName, ".env");
        if (!File.Exists(envPath)) continue;
        foreach (var raw in File.ReadLines(envPath))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || !line.Contains('=')) continue;
            var separator = line.IndexOf('=');
            var key = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim().Trim('"', '\'');
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))
                Environment.SetEnvironmentVariable(key, value);
        }
        break;
    }
}

static string FindContentRoot()
{
    foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
    {
        var directory = new DirectoryInfo(start);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "BilingualVocabApi.csproj")))
                return directory.FullName;
            directory = directory.Parent;
        }
    }
    return AppContext.BaseDirectory;
}

var contentRoot = FindContentRoot();
LoadEnvFileIfExists(contentRoot);
LoadEnvFileIfExists(AppContext.BaseDirectory);
LoadEnvFileIfExists(Directory.GetCurrentDirectory());

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    ContentRootPath = contentRoot
});
builder.Services.AddSingleton<ServerLogEventHub>();
builder.Services.AddSingleton<JsonDatabase>();
builder.Services.AddSingleton<TokenService>();
builder.Services.AddSingleton<GeminiGenerationService>();
builder.Services.AddHostedService<TcpSocketServer>();
await builder.Build().RunAsync();
