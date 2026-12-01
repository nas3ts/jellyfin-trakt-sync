using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Plugin.TraktSync.Models;
using MediaBrowser.Model.Plugins;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.TraktSync.Configuration;

/// <summary>
/// Plugin configuration stored in Jellyfin's plugin configuration system.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    public PluginConfiguration()
    {
        // Default values
        SyncEnabled = false;
        SyncIntervalMinutes = 1440; // 24 hours
        CreateMissingLists = true;
        RemoveOrphanedItems = false;
        TraktListsPrefix = string.Empty;
        SyncAllBoxSets = true;
        SelectedBoxSetIds = new List<string>();
    }

    /// <summary>
    /// Trakt OAuth2 client ID (from trakt.tv/oauth/applications).
    /// Required for both manual token entry and Device Code flow.
    /// </summary>
    public string TraktClientId { get; set; } = string.Empty;

    /// <summary>
    /// Trakt OAuth2 client secret (optional — not required for PKCE/Device Code apps).
    /// Leave blank if your Trakt app was created with PKCE (no secret issued).
    /// </summary>
    public string TraktClientSecret { get; set; } = string.Empty;

    /// <summary>
    /// Trakt OAuth2 access token (obtained via OAuth flow or Device Code flow).
    /// </summary>
    public string TraktAccessToken { get; set; } = string.Empty;

    /// <summary>
    /// Trakt OAuth2 refresh token (for refreshing access tokens).
    /// </summary>
    public string TraktRefreshToken { get; set; } = string.Empty;

    /// <summary>
    /// Trakt username that owns the lists.
    /// </summary>
    public string TraktUsername { get; set; } = string.Empty;

    /// <summary>
    /// Whether automatic sync is enabled.
    /// </summary>
    public bool SyncEnabled { get; set; }

    /// <summary>
    /// Sync interval in minutes.
    /// </summary>
    public int SyncIntervalMinutes { get; set; }

    /// <summary>
    /// Whether to create Trakt lists that don't exist yet.
    /// </summary>
    public bool CreateMissingLists { get; set; }

    /// <summary>
    /// Whether to remove items from Trakt lists that are no longer in Jellyfin BoxSets.
    /// </summary>
    public bool RemoveOrphanedItems { get; set; }

    /// <summary>
    /// Prefix added to Trakt list names to identify synced lists.
    /// </summary>
    public string TraktListsPrefix { get; set; } = "Jellyfin";

    /// <summary>
    /// Last successful sync timestamp.
    /// </summary>
    public DateTime LastSyncAt { get; set; }

    /// <summary>
    /// Number of BoxSets synced in last run.
    /// </summary>
    public int LastSyncedBoxSetCount { get; set; }

    /// <summary>
    /// Number of items synced in last run.
    /// </summary>
    public int LastSyncedItemCount { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether every Jellyfin BoxSet is synced.
    /// When false, only the BoxSets in <see cref="SelectedBoxSetIds"/> are synced.
    /// </summary>
    public bool SyncAllBoxSets { get; set; } = true;

    /// <summary>
    /// Gets or sets the Jellyfin BoxSet IDs selected for syncing when
    /// <see cref="SyncAllBoxSets"/> is false.
    /// </summary>
    public List<string> SelectedBoxSetIds { get; set; } = new();

    /// <summary>
    /// Gets or sets the number of personal lists currently on the Trakt account.
    /// </summary>
    public int TraktListCount { get; set; }

    /// <summary>
    /// Gets or sets the Trakt account's personal-list limit.
    /// </summary>
    public int TraktListLimit { get; set; }

    /// <summary>
    /// Gets or sets a summary of why the last sync did not complete every BoxSet.
    /// </summary>
    public string LastSyncError { get; set; } = string.Empty;
}
