/*
    Aenigma - Federated messaging system
    Copyright © 2023-2026 Romulus-Emanuel Ruja <romulus.ruja@aenigma.ro>

    This file is part of Aenigma project.

    Aenigma is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    Aenigma is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with Aenigma.  If not, see <https://www.gnu.org/licenses/>.
*/

using Enigma5.App.Hubs;
using Enigma5.App.Hubs.Contracts;
using Enigma5.App.Hubs.Filters;
using Enigma5.App.Hubs.Sessions;
using Microsoft.AspNetCore.SignalR;
using Enigma5.App.Resources.Commands;
using Enigma5.App.Extensions;
using Enigma5.App.Hangfire;
using Enigma5.App.Data;
using Enigma5.Security.Contracts;
using Enigma5.App.Common.Extensions;
using Enigma5.Security;
using Hangfire;
using Enigma5.Structures;
using System.Diagnostics.CodeAnalysis;
using Enigma5.App.Hubs.Sessions.Contracts;
using Microsoft.AspNetCore.Mvc;
using Enigma5.App.Common;
using Enigma5.App.NetworkBridge;
using Enigma5.App.UI;
using System.Text.Json.Serialization;
using Enigma5.App.Middlewares;
using Enigma5.App.Common.Utils;
using Enigma5.App.Models;
using Microsoft.Extensions.Primitives;

namespace Enigma5.App;

[ExcludeFromCodeCoverage]
public class StartupConfiguration(IConfiguration configuration)
{
    private readonly IConfiguration _configuration = configuration;

    public void ConfigureServices(IServiceCollection services)
    {
        services.AddSignalR(options =>
        {
            options.KeepAliveInterval = Constants.SignalRKeepAliveInterval;
            options.ClientTimeoutInterval = Constants.SignalRClientTimeoutInterval;
            options.HandshakeTimeout = Constants.SignalRHandshakeTimeout;
            options.MaximumReceiveMessageSize = Constants.SignalRMaximumReceiveMessageSize;
        })
        .AddHubOptions<RoutingHub>(options =>
        {
            options.AddFilter<LogFilter>();
            options.AddFilter<AuthenticatedFilter>();
            options.AddFilter<BlacklistAuthorizationFilter>();
            options.AddFilter<ValidateModelFilter>();
            options.AddFilter<OnionParsingFilter>();
            options.AddFilter<OnionRoutingFilter>();
        });
        services.AddSingleton<ConnectionsMapper>();
        services.AddSingleton<ISessionManager, SessionManager>();
        services.AddSingleton<ICertificateManager, CertificateManager>();
        services.AddSingleton<NetworkGraph>();
        services.AddSingleton<DashboardUIState>();
        services.AddSingleton<Bridge>();
        services.AddSingleton<HubConnectionsProxy>();
        services.AddSingleton<IMessageDispatcher, MessageDispatcher>();
        services.AddSingleton<SqlitePragmaInterceptor>();
        services.AddTransient<SimpleSingleThreadRunner>();
        services.AddTransient<OnionParser>();
        services.AddTransient<AzureClient>();
        services.AddTransient<MediatorHangfireBridge>();
        services.AddTransient<NetworkGraphValidationPolicy>();
        services.AddRazorComponents().AddInteractiveServerComponents();
        services.SetupKeyReader(_configuration);
        services.SetupPassphraseReader(_configuration);
        services.SetupHangfire();
        services.SetupDbContext(_configuration);
        services.SetupDbWriter(_configuration);
        services.SetupMediatR();
        services.AddAntiforgery();
        services.AddOpenApi();
        services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
        });
    }

    public static void Configure(IApplicationBuilder app, IServiceProvider serviceProvider, IWebHostEnvironment env, IConfiguration configuration)
    {
        if (env.IsDevelopment())
        {
            app.UseSwaggerUI(options =>
            {
                options.SwaggerEndpoint(Constants.OpenApiEndpoint, Constants.OpenApiName);
            });
        }
        app.UseRouting();
        app.UseAntiforgery();
        app.UseStaticFiles();
        app.UseMiddleware<HttpBlacklistAuthorizationMiddleware>();
        app.UseEndpoints(endpoints =>
        {
            endpoints.MapRazorComponents<UI.App>().AddInteractiveServerRenderMode();

            if (env.IsDevelopment())
            {
                // Hangfire's own page, for development only. It only tells local requests apart,
                // so it is also blacklisted on the public endpoint.
                endpoints.MapHangfireDashboard(Constants.JobsDashboardEndpoint, new DashboardOptions
                {
                    DashboardTitle = "Aenigma jobs",
                    IsReadOnlyFunc = _ => true
                });
            }

            endpoints.MapHub<RoutingHub>(Constants.OnionRoutingEndpoint);

            endpoints.MapGet(Constants.RootEndpoint, Api.GetInfo)
            .Produces<ServerInfoDto>(StatusCodes.Status200OK, contentType: "application/json")
            .Produces(StatusCodes.Status500InternalServerError)
            .WithDescription("Returns basic node info. Alias for the info endpoint.");

            endpoints.MapGet(Constants.InfoEndpoint, Api.GetInfo)
            .Produces<ServerInfoDto>(StatusCodes.Status200OK, contentType: "application/json")
            .Produces(StatusCodes.Status500InternalServerError)
            .WithDescription("Returns basic node info.");

            endpoints.MapPost(Constants.ShareEndpoint, Api.PostShare)
            .Accepts<SharedDataCreateDto>("application/json")
            .WithMetadata(new RequestSizeLimitAttribute(configuration.GetSharedDataMaxSize()))
            .Produces<SharedDataDto>(StatusCodes.Status200OK, contentType: "application/json")
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status500InternalServerError)
            .WithDescription("Create a new shared data object.");

            endpoints.MapGet(Constants.ShareEndpoint, Api.GetShare)
            .Produces<SharedDataDto>(StatusCodes.Status200OK, contentType: "application/json")
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status500InternalServerError)
            .WithDescription("Returns shared data object by its identification tag.");

            endpoints.MapPut(Constants.IncrementSharedDataAccessCountEndpoint, Api.IncrementSharedDataAccessCount)
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status500InternalServerError)
            .WithDescription("Increment shared data current access count. When current access count equals maximum access count the object is scheduled for removal.");

            endpoints.MapGet(Constants.VerticesEndpoint, Api.GetVertices)
            .Produces<List<VertexDto>>(StatusCodes.Status200OK, contentType: "application/json")
            .Produces(StatusCodes.Status500InternalServerError)
            .WithDescription("Returns a list of all available nodes in the local ledger.");

            endpoints.MapGet(Constants.VertexEndpoint, Api.GetVertex)
            .Produces<VertexDto>(StatusCodes.Status200OK, contentType: "application/json")
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status500InternalServerError)
            .WithDescription("Returns the node object identified by the given address.");

            endpoints.MapGet(Constants.LocalVertexEndpoint, Api.GetLocalVertex)
            .Produces<VertexDto>(StatusCodes.Status200OK, contentType: "application/json")
            .Produces(StatusCodes.Status500InternalServerError)
            .WithDescription("Returns local node object.");

            endpoints.MapPost(Constants.FileEndpoint, Api.PostFile)
            .Accepts<IFormFile>("multipart/form-data")
            .WithMetadata(new IgnoreAntiforgeryTokenAttribute())
            .WithMetadata(new RequestSizeLimitAttribute(configuration.GetSharedFileMaxSize()))
            .WithMetadata(new RequestFormLimitsAttribute
            {
                MultipartBodyLengthLimit = configuration.GetSharedFileMaxSize()
            })
            .DisableAntiforgery()
            .Produces<SharedDataDto>(StatusCodes.Status200OK, contentType: "application/json")
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status500InternalServerError)
            .WithDescription("Upload a new file.");

            endpoints.MapGet(Constants.FileEndpoint, Api.GetFile)
            .Produces(StatusCodes.Status200OK, contentType: "application/octet-stream")
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status500InternalServerError)
            .WithDescription("Download a file by its tag.");

            endpoints.MapPut(Constants.IncrementFileAccessCountEndpoint, Api.IncrementFileAccessCount)
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status500InternalServerError)
            .WithDescription("Increment file current access count. When current access count equals maximum access count the object is scheduled for removal.");

            if (env.IsDevelopment())
            {
                endpoints.MapOpenApi();
            }
        });
        var logger = serviceProvider.GetRequiredService<ILogger<StartupConfiguration>>();
        configuration.WarnAboutInvalidSettings(logger);
        // Configuration files are loaded again when they change; their new values are checked as well.
        ChangeToken.OnChange(configuration.GetReloadToken, () => configuration.WarnAboutInvalidSettings(logger));

        serviceProvider.MigrateDatabase();
        serviceProvider.SetupMasterPassphrase();
        configuration.WarnAboutBlacklistsThatNeverMatch(logger);

        RegisterRecurringJobs(serviceProvider.GetRequiredService<IRecurringJobManager>(), configuration);
    }

    // The recurring jobs of a node, registered at every start. The network bridge job is among them also on a locked
    // node: its run only checks the key there, so that a key unlocked from outside the process is noticed and the
    // node connects to its peers again (Enigma5.Docs, Chapter 11).
    public static void RegisterRecurringJobs(IRecurringJobManager jobs, IConfiguration configuration)
    {
        jobs.AddOrUpdate<MediatorHangfireBridge>(
            Constants.MessagesCleanupRecurringJob,
            bridge => bridge.Send(
                new CleanupMessagesCommand(configuration.GetMessageRetentionPeriod(), configuration.GetSentMessageRetentionPeriod())
            ),
            Constants.MessagesCleanupJobInterval
        );
        jobs.AddOrUpdate<MediatorHangfireBridge>(
            Constants.SharedDataCleanupRecurringJob,
            bridge => bridge.Send(
                new CleanupSharedDataCommand(configuration.GetSharedDataRetentionPeriod())
            ),
            Constants.SharedDataCleanupJobInterval
        );
        jobs.AddOrUpdate<MediatorHangfireBridge>(
            Constants.FilesCleanupRecurringJob,
            bridge => bridge.Send(
                new CleanupFilesCommand(configuration.GetFilesRetentionPeriod())
            ),
            Constants.FilesCleanupJobInterval
        );

        jobs.AddOrUpdate<MediatorHangfireBridge>(
            Constants.GraphCleanupRecurringJob,
            bridge => bridge.Send(new CleanupGraphCommand()),
            Constants.GraphCleanupJobInterval
        );
        jobs.AddOrUpdate<MediatorHangfireBridge>(
            Constants.InvokeNetworkBridgeRecurringJob,
            bridge => bridge.Send(new InvokeNetworkBridgeCommand()),
            Constants.InvokeNetworkBridgeJobInterval
        );
    }
}
