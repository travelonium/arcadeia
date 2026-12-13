/*
 *  Copyright © 2024 Travelonium AB
 *
 *  This file is part of Arcadeia.
 *
 *  Arcadeia is free software: you can redistribute it and/or modify
 *  it under the terms of the GNU Affero General Public License as published
 *  by the Free Software Foundation, either version 3 of the License, or
 *  (at your option) any later version.
 *
 *  Arcadeia is distributed in the hope that it will be useful,
 *  but WITHOUT ANY WARRANTY; without even the implied warranty of
 *  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
 *  GNU Affero General Public License for more details.
 *
 *  You should have received a copy of the GNU Affero General Public License
 *  along with Arcadeia. If not, see <https://www.gnu.org/licenses/>.
 *
 */

using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;
using Arcadeia.Configuration;
using Arcadeia.Services;
using Arcadeia.Hubs;
using Arcadeia.Solr;
using System.Net;
using SolrNet;
using System.Threading.RateLimiting;
using Arcadeia.Controllers;
using Arcadeia.Security;
using Arcadeia.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.RateLimiting;

namespace Arcadeia
{
   public class Startup(IConfiguration configuration)
   {
      public IConfiguration Configuration { get; } = configuration;

      // This method gets called by the runtime. Use this method to add services to the container.
      public void ConfigureServices(IServiceCollection services)
      {
         // Settings
         services.AddOptions<Settings>()
                 .Bind(Configuration)
                 .ValidateDataAnnotations()
                 .ValidateOnStart();

         // Session Settings
         services.AddOptions<SessionSettings>()
                 .Bind(Configuration.GetSection("Session"))
                 .ValidateDataAnnotations()
                 .ValidateOnStart();

         // Thumbnails Settings
         services.AddOptions<ThumbnailsSettings>()
                 .Bind(Configuration.GetSection("Thumbnails"))
                 .ValidateDataAnnotations()
                 .ValidateOnStart();

         // Streaming Settings
         services.AddOptions<StreamingSettings>()
                 .Bind(Configuration.GetSection("Streaming"))
                 .ValidateDataAnnotations()
                 .ValidateOnStart();

         // Supported Extensions Settings
         services.AddOptions<SupportedExtensionsSettings>()
                 .Bind(Configuration.GetSection("SupportedExtensions"))
                 .ValidateDataAnnotations()
                 .ValidateOnStart();

         // FFmpeg Settings
         services.AddOptions<FFmpegSettings>()
                 .Bind(Configuration.GetSection("FFmpeg"))
                 .ValidateDataAnnotations()
                 .ValidateOnStart();

         // Transcription Settings
         services.AddOptions<TranscriptionSettings>()
                 .Bind(Configuration.GetSection("Transcription"))
                 .ValidateDataAnnotations()
                 .ValidateOnStart();

         // yt-dlp Settings
         services.AddOptions<YtDlpSettings>()
                 .Bind(Configuration.GetSection("YtDlp"))
                 .ValidateDataAnnotations()
                 .ValidateOnStart();

         // Solr Settings
         services.AddOptions<SolrSettings>()
                 .Bind(Configuration.GetSection("Solr"))
                 .ValidateDataAnnotations()
                 .ValidateOnStart();

         // Scanner Settings
         services.AddOptions<ScannerSettings>()
                 .Bind(Configuration.GetSection("Scanner"))
                 .ValidateDataAnnotations()
                 .ValidateOnStart();

         // Mounts Settings
         services.AddOptions<List<MountSettings>>()
                 .Bind(Configuration.GetSection("Mounts"))
                 .ValidateDataAnnotations()
                 .ValidateOnStart();

         // Logging Settings
         services.AddOptions<LoggingSettings>()
                 .Bind(Configuration.GetSection("Logging"))
                 .ValidateDataAnnotations()
                 .ValidateOnStart();

         // Known Proxies
         services.AddOptions<List<string>>()
                 .Bind(Configuration.GetSection("KnownProxies"))
                 .ValidateDataAnnotations()
                 .ValidateOnStart();

         services.AddControllersWithViews();

         ConfigureAuthentication(services);

         // Instantiate the SignalR Hub and NotificationService
         // The hub only sends to clients and defines no client-callable method, so the framework's
         // default receive limit (32 KiB) is kept: an unbounded limit would let one connection make
         // the server hold an unfinished message as large as the client cares to keep feeding it.
         services.AddSignalR(options =>
         {
            options.EnableDetailedErrors = true;
         }).AddMessagePackProtocol();

         services.AddSingleton<NotificationService>();
         services.AddSingleton<HubConnections>();

         // Instantiate and configure an HTTPClient
         services.AddHttpClient();

         // Configure the Solr Index Service
         services.AddSolrNet<Models.MediaContainer>(provider =>
         {
            return SolrEndpoint.Resolve(provider.GetRequiredService<IOptions<SolrSettings>>().Value.URL);
         });

         // The index of each core, as every user has one of their own. There's no index to be
         // had of the container itself: it's always the one of a library.
         services.AddSingleton<ISolrIndexFactory, SolrIndexFactory>();
         services.AddSingleton<ISolrCores, SolrCores>();

         // Instantiate the ThumbnailsDatabase
         services.AddSingleton<IThumbnailsDatabase, ThumbnailsDatabase>();

         // Instantiate the MediaLibrary
         services.AddSingleton<IMediaLibraryProvider, MediaLibraryProvider>();

         // The library of whoever asks, which there's none of but in a request
         services.AddHttpContextAccessor();
         services.AddScoped(provider =>
         {
            var context = provider.GetRequiredService<IHttpContextAccessor>().HttpContext
                          ?? throw new InvalidOperationException("There's no request to tell whose library is asked for.");

            return provider.GetRequiredService<IMediaLibraryProvider>().For(context.User)
                   ?? throw new InvalidOperationException("The library of the user is unavailable.");
         });

         // Instantiate the BackgroundTaskQueue used by the Scanner
         services.AddSingleton<IBackgroundTaskQueue, BackgroundTaskQueue>();

         // Start the Component Service looking for the newer versions of the tools and updating them. It's
         // the first to start, as it tells the rest where the updated tools are.
         services.AddSingleton<IComponentService, ComponentService>();
         services.AddHostedService(provider => provider.GetRequiredService<IComponentService>());

         // Start the FileSystem Service
         services.AddSingleton<IFileSystemService, FileSystemService>();
         services.AddHostedService(provider => provider.GetRequiredService<IFileSystemService>());

         // Start the Scanner Hosted Service
         services.AddSingleton<IScannerService, ScannerService>();
         services.AddHostedService(provider => provider.GetRequiredService<IScannerService>());

         // Instantiate the Place Service naming the locations of the photos and the videos
         services.AddSingleton<IPlaceService, PlaceService>();

         // Instantiate the Transcription Queue used by the Transcription Service
         services.AddSingleton<ITranscriptionQueue, TranscriptionQueue>();

         // Start the Transcription Hosted Service
         services.AddSingleton<ITranscriptionService, TranscriptionService>();
         services.AddHostedService(provider => provider.GetRequiredService<ITranscriptionService>());

         // Instantiate the Download Service
         services.AddSingleton<Security.EgressProxy>();
         services.AddHostedService(provider => provider.GetRequiredService<Security.EgressProxy>());
         // Given the proxy explicitly, so a download can never be left to run without it
         services.AddSingleton<IDownloadService>(provider => ActivatorUtilities.CreateInstance<DownloadService>(provider, provider.GetRequiredService<Security.EgressProxy>()));
         services.AddHostedService(provider => provider.GetRequiredService<IDownloadService>());

         // Instantiate the Log Streaming Service
         services.AddSingleton(Program.LogStreamProvider);

         // In production, the React files will be served from this directory
         services.AddSpaStaticFiles(configuration =>
         {
            configuration.RootPath = "wwwroot";
         });

         // Required Session components
         services.AddDistributedMemoryCache();
         services.AddSession(options =>
         {
            options.IdleTimeout = TimeSpan.FromSeconds(Configuration.GetValue<int>("Session:IdleTimeoutSeconds"));
            options.Cookie.HttpOnly = false;
            options.Cookie.IsEssential = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
         });

         // Proxies running on loopback addresses (127.0.0.0/8, [::1]), including the standard localhost
         // address (127.0.0.1), are trusted by default. If other trusted proxies or networks within the
         // organization handle requests between the Internet and the web server, add them to the KnownProxies
         // list in appsettings.json.
         services.Configure<ForwardedHeadersOptions>(options =>
            ConfigureForwardedHeaders(options,
               Configuration.GetSection("KnownProxies").Get<IEnumerable<string>>(),
               Configuration.GetSection("KnownNetworks").Get<IEnumerable<string>>()));
      }

      /// <summary>
      /// Sets the forwarded-header flags and the trusted proxies and networks on the options the
      /// forwarded-headers middleware resolves from DI. All must be set on this one options object:
      /// setting the flags on a fresh instance passed to UseForwardedHeaders (as was done) left the DI
      /// options at their default, loopback-only trust, so the proxy's X-Forwarded-* headers were
      /// discarded and every client appeared to come from the proxy's address — one shared bucket for
      /// the sign-in limiter. A proxy on a container network does not have a fixed address to list in
      /// KnownProxies, so the bundled stack pins the network's subnet and names it in KnownNetworks.
      /// With neither configured the default stays fail-closed: no forwarded header is trusted.
      /// </summary>
      internal static void ConfigureForwardedHeaders(ForwardedHeadersOptions options, IEnumerable<string>? knownProxies, IEnumerable<string>? knownNetworks)
      {
         options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

         foreach (var address in knownProxies ?? [])
         {
            options.KnownProxies.Add(IPAddress.Parse(address));
         }

         foreach (var network in knownNetworks ?? [])
         {
            options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
         }
      }

      /// <summary>
      /// The signing in of the users and what they're allowed, see AccessHandler for how a
      /// public instance with the authentication disabled is let through.
      /// </summary>
      private void ConfigureAuthentication(IServiceCollection services)
      {
         var data = Configuration.GetValue<string>("Thumbnails:Database:Path") ?? "data";
         var days = Configuration.GetValue<int?>("Security:Authentication:ExpirationDays") ?? 30;

         services.AddSingleton<IUserStore, UserStore>();
         services.AddSingleton<IRestrictionStore, RestrictionStore>();
         services.AddSingleton<RestrictionService>();

         // Makes the first-admin setup token at a start with no users, and asks for it in the setup.
         services.AddSingleton<Security.ISetupToken, Security.SetupToken>();
         services.AddHostedService(provider => (Security.SetupToken)provider.GetRequiredService<Security.ISetupToken>());
         services.AddMemoryCache();

         // The keys the cookies are protected with are kept with the data, or everyone would be
         // signed out whenever the container is recreated.
         services.AddDataProtection()
                 .SetApplicationName("Arcadeia")
                 .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(data, "keys")));

         services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
                 .AddCookie(options =>
                 {
                    options.Cookie.Name = "Arcadeia";
                    options.Cookie.HttpOnly = true;
                    options.Cookie.IsEssential = true;
                    // Never sent along with a request of another site, which is what keeps one
                    // from acting as the user who's signed in.
                    options.Cookie.SameSite = SameSiteMode.Strict;
                    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                    options.ExpireTimeSpan = TimeSpan.FromDays(days);
                    options.SlidingExpiration = true;

                    // It's an API that's asked, which is answered with a status and never redirected
                    options.Events.OnRedirectToLogin = context =>
                    {
                       context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                       return Task.CompletedTask;
                    };
                    options.Events.OnRedirectToAccessDenied = context =>
                    {
                       context.Response.StatusCode = StatusCodes.Status403Forbidden;
                       return Task.CompletedTask;
                    };

                    // A cookie is good only for as long as the user it was issued to is who they were
                    options.Events.OnValidatePrincipal = async context =>
                    {
                       var users = context.HttpContext.RequestServices.GetRequiredService<IUserStore>();
                       var user = context.Principal?.Id() is string id ? users.Get(id) : null;

                       if (user is null || user.Disabled || user.Stamp != context.Principal?.FindFirst(Access.Stamp)?.Value)
                       {
                          context.RejectPrincipal();
                          await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                       }
                    };
                 });

         services.AddSingleton<IAuthorizationHandler, AccessHandler>();

         var user = new AuthorizationPolicyBuilder().AddRequirements(new AccessRequirement(admin: false)).Build();
         var admin = new AuthorizationPolicyBuilder().AddRequirements(new AccessRequirement(admin: true)).Build();

         services.AddAuthorizationBuilder()
                 .SetDefaultPolicy(user)
                 // Everything is for the users alone unless it says otherwise
                 .SetFallbackPolicy(user)
                 .AddPolicy(Access.Admin, admin);

         services.AddRateLimiter(options =>
         {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            // The guessing of passwords is slowed down to a few tries a minute from an address
            options.AddPolicy(AuthController.RateLimit, context => RateLimitPartition.GetFixedWindowLimiter(
               context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
               _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
         });
      }

      // This method gets called by the runtime. Use this method to configure the HTTP request pipeline.
      public void Configure(IApplicationBuilder app, IWebHostEnvironment env)
      {
         if (env.IsDevelopment())
         {
            app.UseDeveloperExceptionPage();
         }
         else
         {
            app.UseHsts();
            app.UseExceptionHandler("/Error");
         }

         if (env.IsProduction())
         {
            // Use the options configured in DI (flags plus KnownProxies), not a fresh instance that
            // would fall back to trusting loopback only and so ignore the proxy's forwarded headers.
            app.UseForwardedHeaders();
         }

         app.UseAuthentication();

         app.UseStaticFiles();
         app.UseSpaStaticFiles();

         app.UseRouting();

         app.UseRateLimiter();
         app.UseAuthorization();

         app.UseSession();
         app.UseMiddleware<SessionMiddleware>();

         app.UseEndpoints(endpoints =>
         {
            endpoints.MapControllers();
            endpoints.MapHub<SignalRHub>("/signalr", options =>
            {
               options.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets
                                    | Microsoft.AspNetCore.Http.Connections.HttpTransportType.ServerSentEvents
                                    | Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
            });
         });

         app.UseSpa(spa =>
         {
            spa.Options.SourcePath = "UI";

            if (env.IsDevelopment())
            {
               spa.UseProxyToSpaDevelopmentServer("http://localhost:5173");
            }
         });
      }
   }
}
