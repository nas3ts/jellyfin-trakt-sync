using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.TraktSync.Configuration;
using Jellyfin.Plugin.TraktSync.Models;
using Jellyfin.Plugin.TraktSync.Services;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.TraktSync;

/// <summary>
/// Main plugin class for Jellyfin Trakt Sync.
/// Syncs Jellyfin BoxSets as Trakt lists.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    private readonly IServerApplicationHost _appHost;
    private readonly IUserManager _userManager;
    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<Plugin> _logger;
    private TraktSyncService? _syncService;

    public override string Name => "Jellyfin Trakt Sync";

    public override Guid Id => Guid.Parse("e874be83-fe36-4568-abac-f5ce0574b410");

    public override string Description => "Syncs Jellyfin BoxSets to Trakt lists.";

    /// <summary>
    /// Gets the active plugin instance.
    /// </summary>
    public static Plugin? Instance { get; private set; }

    public IEnumerable<PluginPageInfo> GetPages()
    {
        return new[]
        {
            new PluginPageInfo
            {
                Name = "TraktSync",
                EmbeddedResourcePath = "Jellyfin.Plugin.TraktSync.Web.config.html",
                DisplayName = "Trakt Sync",
            }
        };
    }

    public Plugin(
        IApplicationPaths applicationPaths,
        IXmlSerializer xmlSerializer,
        IServerApplicationHost appHost,
        IUserManager userManager,
        ILibraryManager libraryManager,
        ILogger<Plugin> logger)
        : base(applicationPaths, xmlSerializer)
    {
        _appHost = appHost;
        _userManager = userManager;
        _libraryManager = libraryManager;
        _logger = logger;
        Instance = this;

        if (Configuration.SyncEnabled)
        {
            try
            {
                _syncService = new TraktSyncService(
                    _userManager,
                    _libraryManager,
                    Configuration,
                    _logger);
                _syncService.StartScheduledSync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not start Trakt Sync on startup");
            }
        }
    }

    public override void UpdateConfiguration(BasePluginConfiguration updatedConfiguration)
    {
        base.UpdateConfiguration(updatedConfiguration);

        // Restart scheduled sync with new config. Never fail the save because of it.
        try
        {
            _syncService?.StopScheduledSync();
            _syncService = null;

            if (Configuration.SyncEnabled)
            {
                _syncService = new TraktSyncService(
                    _userManager,
                    _libraryManager,
                    Configuration,
                    _logger);
                _syncService.StartScheduledSync();
                _logger.LogInformation("Trakt Sync scheduled sync started");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not start Trakt Sync scheduled sync");
        }
    }

    /// <summary>
    /// Manually trigger a sync of all BoxSets to Trakt.
    /// </summary>
    public async Task SyncAllBoxSetsAsync()
    {
        _logger.LogInformation("Manual sync triggered");
        if (_syncService == null)
        {
            _syncService = new TraktSyncService(
                _userManager,
                _libraryManager,
                Configuration,
                _logger);
        }
        await _syncService.SyncAllBoxSetsAsync();
    }

    /// <summary>
    /// Starts the Trakt Device Code OAuth flow.
    /// Returns the device code response with user code and verification URL.
    /// </summary>
    public async Task<DeviceCodeResponse?> StartDeviceCodeFlowAsync()
    {
        _logger.LogInformation("Starting Trakt device code flow");
        if (_syncService == null)
        {
            _syncService = new TraktSyncService(
                _userManager,
                _libraryManager,
                Configuration,
                _logger);
        }
        return await _syncService.StartDeviceCodeFlowAsync();
    }

    /// <summary>
    /// Polls Trakt for an access token after the user has authorized the device code.
    /// </summary>
    public async Task<bool> PollForDeviceTokenAsync(string deviceCode)
    {
        _logger.LogInformation("Polling for Trakt device token");
        if (_syncService == null)
        {
            _syncService = new TraktSyncService(
                _userManager,
                _libraryManager,
                Configuration,
                _logger);
        }
        return await _syncService.PollForDeviceTokenAsync(deviceCode);
    }
}
