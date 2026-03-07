using Microsoft.Extensions.FileProviders;
using System.CommandLine;

namespace Jerry;

public class Program
{
    public static async Task Main(string[] args)
    {
        var rootCommand = BuildCommand();

        try
        {
            await rootCommand.Parse(args).InvokeAsync();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Unhandled exception: {ex.Message}");
            Environment.Exit(1);
        }
    }

    private static RootCommand BuildCommand()
    {
        var directoryOption = new Option<string>("--directory", ["-d"])
        {
            Description = "Web content directory.",
            DefaultValueFactory = _ => "."
        };

        var portOption = new Option<int>("--port", ["-p"])
        {
            Description = "HTTP server port.",
            DefaultValueFactory = _ => 8080
        };

        var httpsOption = new Option<bool>("--use-https")
        {
            Description = "Enable HTTPS",
            DefaultValueFactory = _ => false
        };

        var verboseOption = new Option<bool>("--verbose", ["-v"])
        {
            Description = "Verbose log",
            DefaultValueFactory = _ => false
        };

        var browserOption = new Option<bool>("--directory-browser")
        {
            Description = "Directory browser",
            DefaultValueFactory = _ => false
        };

        var certOption = new Option<string?>("--cert")
        {
            Description = "Path to a PFX certificate file for HTTPS."
        };

        var certPasswordOption = new Option<string?>("--cert-password")
        {
            Description = "Password for the PFX certificate file."
        };

        var rootCommand = new RootCommand("Jerry, a static web server based on ASP.NET Core.");
        rootCommand.Add(directoryOption);
        rootCommand.Add(portOption);
        rootCommand.Add(httpsOption);
        rootCommand.Add(browserOption);
        rootCommand.Add(verboseOption);
        rootCommand.Add(certOption);
        rootCommand.Add(certPasswordOption);

        rootCommand.SetAction(async (parseResult, cancellationToken) =>
        {
            var path = parseResult.GetValue(directoryOption)!;
            var port = parseResult.GetValue(portOption);
            var https = parseResult.GetValue(httpsOption);
            var directoryBrowser = parseResult.GetValue(browserOption);
            var verbose = parseResult.GetValue(verboseOption);
            var certPath = parseResult.GetValue(certOption);
            var certPassword = parseResult.GetValue(certPasswordOption);

            var webRoot = Path.GetFullPath(path);
            if (!Directory.Exists(webRoot))
            {
                Console.Error.WriteLine($"Error: directory '{webRoot}' does not exist.");
                Environment.Exit(1);
                return;
            }

            var host = BuildApp(webRoot, port, https, directoryBrowser, verbose, certPath, certPassword);
            host.Logger.LogInformation("Serving directory: '{WebRoot}'", webRoot);
            await host.RunAsync(cancellationToken);
            Console.WriteLine("Server stopped.");
        });

        return rootCommand;
    }

    private static WebApplication BuildApp(string webRoot, int port, bool https, bool directoryBrowser, bool verbose, string? certPath, string? certPassword)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            WebRootPath = webRoot
        });

        builder.Logging.SetMinimumLevel(verbose ? LogLevel.Debug : LogLevel.Information);

        if (directoryBrowser) builder.Services.AddDirectoryBrowser();

        builder.Services.AddResponseCompression();

        ConfigureKestrel(builder.WebHost, port, https, certPath, certPassword);

        var host = builder.Build();

        ConfigureMiddleware(host, directoryBrowser);

        return host;
    }

    private static void ConfigureKestrel(IWebHostBuilder webHostBuilder, int port, bool https, string? certPath, string? certPassword)
    {
        webHostBuilder.ConfigureKestrel(options =>
        {
            if (https || !string.IsNullOrEmpty(certPath))
            {
                options.ListenAnyIP(port, listenOptions =>
                {
                    if (!string.IsNullOrEmpty(certPath))
                    {
                        listenOptions.UseHttps(certPath, certPassword);
                    }
                    else
                    {
                        listenOptions.UseHttps();
                    }
                });
            }
            else
            {
                options.ListenAnyIP(port);
            }

            options.AddServerHeader = false;
        });
    }

    private static void ConfigureMiddleware(WebApplication host, bool directoryBrowser)
    {
        host.UseResponseCompression();
        host.UseDefaultFiles();
        host.UseStaticFiles(new StaticFileOptions
        {
            ServeUnknownFileTypes = true
        });

        if (directoryBrowser)
        {
            var fileProvider = new PhysicalFileProvider(host.Environment.WebRootPath);
            host.UseDirectoryBrowser(new DirectoryBrowserOptions
            {
                FileProvider = fileProvider
            });
        }
    }

    }