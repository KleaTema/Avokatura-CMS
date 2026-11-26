using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Ash.OpenApiDump;

/// <summary>
/// dotnet run --project src/backend/Tools/Ash.OpenApiDump -- &lt;output.json&gt;, then
/// npx openapi-typescript &lt;output.json&gt; -o src/frontend/src/api/schema.d.ts (what npm run gen:api does from :5004).
/// </summary>
public static class OpenApiDumpProgram
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length != 1)
        {
            await Console.Error.WriteLineAsync("Usage: Ash.OpenApiDump <output.json>");
            return 1;
        }

        Environment.SetEnvironmentVariable("Jobs__Enabled", "false");
        Environment.SetEnvironmentVariable("Scanner__Job__Enabled", "false");
        Environment.SetEnvironmentVariable("Email__Enabled", "false");
        // the factory looks for the content root before ConfigureWebHost (it fails when built into an artifacts folder)
        Environment.SetEnvironmentVariable("ASPNETCORE_TEST_CONTENTROOT_ASH_API", DumpHost.ApiContentRoot());

        await using var host = new DumpHost();
        using var client = host.CreateClient();
        var json = await client.GetStringAsync("/openapi/v1.json");
        await File.WriteAllTextAsync(args[0], json);
        Console.WriteLine($"OpenAPI written to {args[0]} ({json.Length} characters).");
        return 0;
    }
}

/// <summary>The API in Development (the developer's user secrets), with its real content root (Host/Ash.Api).</summary>
internal sealed class DumpHost : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseContentRoot(ApiContentRoot());
    }

    /// <summary>src/backend/Host/Ash.Api: above the output folder, else from the working directory (repository root).</summary>
    public static string ApiContentRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                foreach (var path in new[] { Path.Combine(dir.FullName, "Host", "Ash.Api"), Path.Combine(dir.FullName, "src", "backend", "Host", "Ash.Api") })
                {
                    if (File.Exists(Path.Combine(path, "Ash.Api.csproj")))
                    {
                        return path;
                    }
                }
            }
        }

        throw new DirectoryNotFoundException("src/backend/Host/Ash.Api not found; run from the repository root.");
    }
}
