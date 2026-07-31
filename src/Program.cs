using Microsoft.Extensions.FileProviders;
using System.CommandLine;

namespace Jerry;

public class Program
{
    private const int MinPort = 1;
    private const int MaxPort = 65535;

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
            Description = $"HTTP server port. Must be between {MinPort} and {MaxPort}.",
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

        var noCacheOption = new Option<bool>("--no-cache")
        {
            Description = "Disable browser caching for served responses.",
            DefaultValueFactory = _ => false
        };

        var spaFallbackOption = new Option<bool>("--spa-fallback")
        {
            Description = "Serve index.html for unknown extensionless paths.",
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

        var certPasswordEnvOption = new Option<string?>("--cert-password-env")
        {
            Description = "Environment variable name that contains the PFX certificate password."
        };

        var rootCommand = new RootCommand("Jerry, a static web server based on ASP.NET Core.");
        rootCommand.Add(directoryOption);
        rootCommand.Add(portOption);
        rootCommand.Add(httpsOption);
        rootCommand.Add(browserOption);
        rootCommand.Add(verboseOption);
        rootCommand.Add(noCacheOption);
        rootCommand.Add(spaFallbackOption);
        rootCommand.Add(certOption);
        rootCommand.Add(certPasswordOption);
        rootCommand.Add(certPasswordEnvOption);

        rootCommand.SetAction(async (parseResult, cancellationToken) =>
        {
            var path = parseResult.GetValue(directoryOption)!;
            var port = parseResult.GetValue(portOption);
            var https = parseResult.GetValue(httpsOption);
            var directoryBrowser = parseResult.GetValue(browserOption);
            var verbose = parseResult.GetValue(verboseOption);
            var noCache = parseResult.GetValue(noCacheOption);
            var spaFallback = parseResult.GetValue(spaFallbackOption);
            var certPath = parseResult.GetValue(certOption);
            var certPassword = parseResult.GetValue(certPasswordOption);
            var certPasswordEnv = parseResult.GetValue(certPasswordEnvOption);

            if (!TryValidateOptions(path, port, certPath, certPassword, certPasswordEnv, out var webRoot, out var resolvedCertPath, out var resolvedCertPassword))
            {
                Environment.ExitCode = 1;
                return;
            }

            var host = BuildApp(webRoot, port, https, directoryBrowser, verbose, noCache, spaFallback, resolvedCertPath, resolvedCertPassword);
            host.Logger.LogInformation("Serving directory: '{WebRoot}'", webRoot);
            await host.RunAsync(cancellationToken);
            Console.WriteLine("Server stopped.");
        });

        return rootCommand;
    }

    private static bool TryValidateOptions(string path, int port, string? certPath, string? certPassword, string? certPasswordEnv, out string webRoot, out string? resolvedCertPath, out string? resolvedCertPassword)
    {
        webRoot = string.Empty;
        resolvedCertPath = null;
        resolvedCertPassword = certPassword;

        if (port is < MinPort or > MaxPort)
        {
            return WriteError($"port must be between {MinPort} and {MaxPort}.");
        }

        if (!TryGetFullPath(path, "directory", out webRoot))
        {
            return false;
        }

        if (!Directory.Exists(webRoot))
        {
            return WriteError($"directory '{webRoot}' does not exist.");
        }

        if (certPath is not null && string.IsNullOrWhiteSpace(certPath))
        {
            return WriteError("certificate path cannot be empty.");
        }

        if (certPasswordEnv is not null && string.IsNullOrWhiteSpace(certPasswordEnv))
        {
            return WriteError("certificate password environment variable name cannot be empty.");
        }

        if (!string.IsNullOrWhiteSpace(certPasswordEnv) && certPassword is not null)
        {
            return WriteError("use either --cert-password or --cert-password-env, not both.");
        }

        if ((certPassword is not null || !string.IsNullOrWhiteSpace(certPasswordEnv)) && string.IsNullOrWhiteSpace(certPath))
        {
            return WriteError("certificate password requires --cert.");
        }

        if (!string.IsNullOrWhiteSpace(certPasswordEnv))
        {
            resolvedCertPassword = Environment.GetEnvironmentVariable(certPasswordEnv);
            if (resolvedCertPassword is null)
            {
                return WriteError($"environment variable '{certPasswordEnv}' is not set.");
            }
        }

        if (!string.IsNullOrWhiteSpace(certPath))
        {
            if (!TryGetFullPath(certPath, "certificate path", out var fullCertPath))
            {
                return false;
            }

            if (!File.Exists(fullCertPath))
            {
                return WriteError($"certificate file '{fullCertPath}' does not exist.");
            }

            resolvedCertPath = fullCertPath;
        }

        return true;
    }

    private static bool TryGetFullPath(string path, string name, out string fullPath)
    {
        fullPath = string.Empty;

        if (string.IsNullOrWhiteSpace(path))
        {
            return WriteError($"{name} cannot be empty.");
        }

        try
        {
            fullPath = Path.GetFullPath(path);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return WriteError($"{name} is invalid: {ex.Message}");
        }
    }

    private static bool WriteError(string message)
    {
        Console.Error.WriteLine($"Error: {message}");
        return false;
    }

    private static WebApplication BuildApp(string webRoot, int port, bool https, bool directoryBrowser, bool verbose, bool noCache, bool spaFallback, string? certPath, string? certPassword)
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

        ConfigureMiddleware(host, directoryBrowser, noCache, spaFallback);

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

    private static void ConfigureMiddleware(WebApplication host, bool directoryBrowser, bool noCache, bool spaFallback)
    {
        if (noCache)
        {
            host.Use(async (context, next) =>
            {
                context.Response.Headers.CacheControl = "no-store, no-cache, max-age=0";
                context.Response.Headers.Pragma = "no-cache";
                context.Response.Headers.Expires = "0";

                await next();
            });
        }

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

        if (spaFallback)
        {
            var fileProvider = new PhysicalFileProvider(host.Environment.WebRootPath);
            host.Use(async (context, next) =>
            {
                await next();

                if (context.Response.HasStarted ||
                    context.Response.StatusCode != StatusCodes.Status404NotFound ||
                    (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method)) ||
                    Path.HasExtension(context.Request.Path.Value))
                {
                    return;
                }

                var indexFile = fileProvider.GetFileInfo("index.html");
                if (!indexFile.Exists)
                {
                    return;
                }

                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "text/html; charset=utf-8";
                await context.Response.SendFileAsync(indexFile, context.RequestAborted);
            });
        }
    }
}
