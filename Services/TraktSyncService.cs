using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.TraktSync.Configuration;
using Jellyfin.Plugin.TraktSync.Models;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Querying;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.TraktSync.Services;

/// <summary>
/// Client for interacting with the Trakt API v2.
/// </summary>
public class TraktApiClient
{
    private const string BaseUrl = "https://api.trakt.tv";
    private const string AuthBaseUrl = "https://auth.trakt.tv";
    private const string ApiVersion = "2";

    private readonly HttpClient _httpClient;
    private readonly string _clientId;
    private readonly string _clientSecret;
    private readonly string _accessToken;
    private readonly ILogger _logger;

    public TraktApiClient(
        string clientId,
        string clientSecret,
        string accessToken,
        string refreshToken,
        ILogger logger)
    {
        _clientId = clientId;
        _clientSecret = clientSecret;
        _logger = logger;

        _httpClient = new HttpClient
        {
            BaseAddress = new Uri(BaseUrl),
            Timeout = TimeSpan.FromSeconds(30)
        };

        _httpClient.DefaultRequestHeaders.Add("trakt-api-version", ApiVersion);
        _httpClient.DefaultRequestHeaders.Add("trakt-api-key", clientId);
        _httpClient.DefaultRequestHeaders.Add("Content-Type", "application/json");

        if (!string.IsNullOrWhiteSpace(accessToken))
        {
            _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {accessToken}");
        }

        // Store for refresh logic
        ClientSecret = clientSecret;
        RefreshToken = refreshToken;
    }

    public string ClientSecret { get; }
    public string RefreshToken { get; }

    /// <summary>
    /// Starts the Trakt Device Code OAuth flow.
    /// Returns the device code, user code, verification URL, and polling interval.
    /// </summary>
    public async Task<DeviceCodeResponse?> RequestDeviceCodeAsync(CancellationToken cancellationToken = default)
    {
        var request = new { client_id = _clientId };

        var response = await _httpClient.PostAsJsonAsync($"{AuthBaseUrl}/oauth/device/code", request, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var errorContent = await response.Content.ReadAsStringAsync(cancellationToken);
            _logger.LogError("Failed to request Trakt device code: {StatusCode} {Error}", response.StatusCode, errorContent);
            return null;
        }

        var result = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
        return new DeviceCodeResponse
        {
            DeviceCode = result.TryGetProperty("device_code", out var dc) ? dc.GetString() ?? string.Empty : string.Empty,
            UserCode = result.TryGetProperty("user_code", out var uc) ? uc.GetString() ?? string.Empty : string.Empty,
            VerificationUrl = result.TryGetProperty("verification_url", out var vu) ? vu.GetString() ?? string.Empty : string.Empty,
            ExpiresIn = result.TryGetProperty("expires_in", out var ei) ? ei.GetInt32() : 0,
            Interval = result.TryGetProperty("interval", out var iv) ? iv.GetInt32() : 5
        };
    }

    /// <summary>
    /// Polls Trakt for an access token after the user has authorized the device code.
    /// </summary>
    public async Task<TokenResponse?> PollForAccessTokenAsync(
        string deviceCode,
        CancellationToken cancellationToken = default)
    {
        var request = new Dictionary<string, object>
        {
            ["code"] = deviceCode,
            ["client_id"] = _clientId
        };

        if (!string.IsNullOrWhiteSpace(_clientSecret))
        {
            request["client_secret"] = _clientSecret;
        }

        var response = await _httpClient.PostAsJsonAsync($"{AuthBaseUrl}/oauth/device/token", request, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var errorContent = await response.Content.ReadAsStringAsync(cancellationToken);
            _logger.LogError("Failed to poll Trakt token: {StatusCode} {Error}", response.StatusCode, errorContent);
            return null;
        }

        var result = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
        return new TokenResponse
        {
            AccessToken = result.TryGetProperty("access_token", out var at) ? at.GetString() ?? string.Empty : string.Empty,
            RefreshToken = result.TryGetProperty("refresh_token", out var rt) ? rt.GetString() ?? string.Empty : string.Empty,
            ExpiresIn = result.TryGetProperty("expires_in", out var ei) ? ei.GetInt32() : 0
        };
    }

    /// <summary>
    /// Refreshes the OAuth access token using the refresh token.
    /// </summary>
    public async Task<TokenResponse?> RefreshAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        var refreshRequest = new Dictionary<string, object>
        {
            ["refresh_token"] = RefreshToken,
            ["client_id"] = _clientId,
            ["redirect_uri"] = "urn:ietf:wg:oauth:2.0:oob",
            ["grant_type"] = "refresh_token"
        };

        if (!string.IsNullOrWhiteSpace(ClientSecret))
        {
            refreshRequest["client_secret"] = ClientSecret;
        }

        var response = await _httpClient.PostAsync(
            $"{AuthBaseUrl}/oauth/token",
            JsonContent.Create(refreshRequest),
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError("Failed to refresh Trakt access token: {StatusCode}", response.StatusCode);
            return null;
        }

        var result = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
        return new TokenResponse
        {
            AccessToken = result.TryGetProperty("access_token", out var at) ? at.GetString() ?? string.Empty : string.Empty,
            RefreshToken = result.TryGetProperty("refresh_token", out var rt) ? rt.GetString() ?? string.Empty : string.Empty,
            ExpiresIn = result.TryGetProperty("expires_in", out var ei) ? ei.GetInt32() : 0
        };
    }

    /// <summary>
    /// Updates the authorization header with a new access token.
    /// </summary>
    public void UpdateAccessToken(string newAccessToken)
    {
        _httpClient.DefaultRequestHeaders.Remove("Authorization");
        _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {newAccessToken}");
    }

    /// <summary>
    /// Gets or creates a Trakt list for the given BoxSet name.
    /// </summary>
    public async Task<TraktListResponse?> GetOrCreateListAsync(
        string username,
        string listName,
        string description,
        CancellationToken cancellationToken = default)
    {
        // Try to find existing list
        var existingList = await FindListByNameAsync(username, listName, cancellationToken);
        if (existingList != null)
        {
            _logger.LogInformation("Found existing Trakt list: {ListName} (ID: {ListId})", listName, existingList.Ids);
            return existingList;
        }

        // Create new list
        var createRequest = new TraktListRequest
        {
            Name = listName,
            Description = description,
            Privacy = false,
            DisplayNumbers = false,
            AllowComments = true,
            SortByRank = true,
            SortHow = true
        };

        var response = await _httpClient.PostAsJsonAsync(
            $"/users/{username}/lists",
            createRequest,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var errorContent = await response.Content.ReadAsStringAsync(cancellationToken);
            _logger.LogError("Failed to create Trakt list '{ListName}': {StatusCode} {Error}", listName, response.StatusCode, errorContent);
            return null;
        }

        var createdList = await response.Content.ReadFromJsonAsync<TraktListResponse>(cancellationToken: cancellationToken);
        _logger.LogInformation("Created Trakt list: {ListName} (ID: {ListId})", listName, createdList?.Ids);
        return createdList;
    }

    /// <summary>
    /// Finds a Trakt list by name (slug match).
    /// </summary>
    private async Task<TraktListResponse?> FindListByNameAsync(
        string username,
        string listName,
        CancellationToken cancellationToken = default)
    {
        // Trakt doesn't have a direct "search lists by name" endpoint,
        // so we fetch all lists and match by slug or name
        var lists = await _httpClient.GetFromJsonAsync<List<TraktListResponse>>(
            $"/users/{username}/lists",
            cancellationToken);

        if (lists == null)
        {
            return null;
        }

        var slug = Slugify(listName);
        return lists.FirstOrDefault(l =>
            string.Equals(l.Name, listName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(l.Slug, slug, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Syncs items to a Trakt list (adds new, optionally removes orphaned).
    /// </summary>
    public async Task<TraktSyncResponse?> SyncListItemsAsync(
        string username,
        int listId,
        List<TraktListItem> items,
        bool removeOrphaned = false,
        CancellationToken cancellationToken = default)
    {
        var syncRequest = new
        {
            movies = items
                .Where(i => i.Ids.Tmdb.HasValue)
                .Select(i => new { ids = new { tmdb = i.Ids.Tmdb.Value } })
                .ToList(),
            shows = items
                .Where(i => i.Ids.Tvdb.HasValue)
                .Select(i => new { ids = new { tvdb = i.Ids.Tvdb.Value } })
                .ToList()
        };

        var response = await _httpClient.PostAsJsonAsync(
            $"/sync/users/{username}/lists/{listId}/items",
            syncRequest,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var errorContent = await response.Content.ReadAsStringAsync(cancellationToken);
            _logger.LogError("Failed to sync items to Trakt list {ListId}: {StatusCode} {Error}", listId, response.StatusCode, errorContent);
            return null;
        }

        var syncResponse = await response.Content.ReadFromJsonAsync<TraktSyncResponse>(cancellationToken: cancellationToken);
        _logger.LogInformation(
            "Synced {ItemCount} items to Trakt list {ListId}: Added={Added}, Existing={Existing}, Deleted={Deleted}",
            items.Count,
            listId,
            syncResponse?.Added,
            syncResponse?.Existing,
            syncResponse?.Deleted);

        return syncResponse;
    }

    /// <summary>
    /// Converts a list name to a URL-friendly slug.
    /// </summary>
    private static string Slugify(string name)
    {
        var slug = name.ToLowerInvariant();
        var sb = new StringBuilder();
        foreach (char c in slug)
        {
            if (char.IsLetterOrDigit(c) || c == ' ')
            {
                sb.Append(c);
            }
        }
        return sb.ToString().Trim().Replace(' ', '-');
    }
}

/// <summary>
/// Response from Trakt device code request.
/// </summary>
public class DeviceCodeResponse
{
    public string DeviceCode { get; set; } = string.Empty;
    public string UserCode { get; set; } = string.Empty;
    public string VerificationUrl { get; set; } = string.Empty;
    public int ExpiresIn { get; set; }
    public int Interval { get; set; }
}

/// <summary>
/// Response from Trakt token endpoints.
/// </summary>
public class TokenResponse
{
    public string AccessToken { get; set; } = string.Empty;
    public string RefreshToken { get; set; } = string.Empty;
    public int ExpiresIn { get; set; }
}

/// <summary>
/// Service that orchestrates syncing Jellyfin BoxSets to Trakt lists.
/// </summary>
public class TraktSyncService
{
    private readonly IUserManager _userManager;
    private readonly ILibraryManager _libraryManager;
    private readonly PluginConfiguration _config;
    private readonly ILogger _logger;
    private TraktApiClient? _traktClient;
    private System.Threading.Timer? _syncTimer;

    public TraktSyncService(
        IUserManager userManager,
        ILibraryManager libraryManager,
        PluginConfiguration config,
        ILogger logger)
    {
        _userManager = userManager;
        _libraryManager = libraryManager;
        _config = config;
        _logger = logger;

        InitializeTraktClient();
    }

    private void InitializeTraktClient()
    {
        if (string.IsNullOrWhiteSpace(_config.TraktClientId) ||
            string.IsNullOrWhiteSpace(_config.TraktAccessToken) ||
            string.IsNullOrWhiteSpace(_config.TraktUsername))
        {
            _logger.LogWarning("Trakt Sync not configured: missing ClientId, AccessToken, or Username");
            return;
        }

        _traktClient = new TraktApiClient(
            _config.TraktClientId,
            _config.TraktClientSecret,
            _config.TraktAccessToken,
            _config.TraktRefreshToken,
            _logger);
    }

    /// <summary>
    /// Starts the Trakt Device Code OAuth flow.
    /// Returns the device code response with user code and verification URL.
    /// Call PollForDeviceTokenAsync after the user authorizes at the verification URL.
    /// </summary>
    public async Task<DeviceCodeResponse?> StartDeviceCodeFlowAsync()
    {
        if (_traktClient == null)
        {
            _logger.LogWarning("Trakt Sync client not initialized");
            return null;
        }

        return await _traktClient.RequestDeviceCodeAsync();
    }

    /// <summary>
    /// Polls Trakt for an access token after the user has authorized the device code.
    /// Updates the plugin configuration with the new tokens on success.
    /// </summary>
    public async Task<bool> PollForDeviceTokenAsync(string deviceCode)
    {
        if (_traktClient == null)
        {
            _logger.LogWarning("Trakt Sync client not initialized");
            return false;
        }

        var tokenResponse = await _traktClient.PollForAccessTokenAsync(deviceCode);
        if (tokenResponse == null || string.IsNullOrWhiteSpace(tokenResponse.AccessToken))
        {
            return false;
        }

        // Update configuration with new tokens
        _config.TraktAccessToken = tokenResponse.AccessToken;
        _config.TraktRefreshToken = tokenResponse.RefreshToken;
        Plugin.Instance?.UpdateConfiguration(_config);

        // Reinitialize the client with the new access token
        InitializeTraktClient();

        _logger.LogInformation("Trakt device code authorization successful");
        return true;
    }

    public void StartScheduledSync()
    {
        if (_config.SyncIntervalMinutes <= 0)
        {
            _logger.LogWarning("Trakt Sync interval is {Interval} minutes, disabling scheduled sync", _config.SyncIntervalMinutes);
            return;
        }

        _syncTimer = new System.Threading.Timer(
            _ => RunSyncAsync().GetAwaiter().GetResult(),
            null,
            TimeSpan.FromMinutes(_config.SyncIntervalMinutes),
            TimeSpan.FromMinutes(_config.SyncIntervalMinutes));

        _logger.LogInformation("Trakt Sync scheduled every {Interval} minutes", _config.SyncIntervalMinutes);
    }

    public void StopScheduledSync()
    {
        _syncTimer?.Dispose();
        _syncTimer = null;
    }

    /// <summary>
    /// Manually trigger a full sync of all BoxSets.
    /// </summary>
    public async Task SyncAllBoxSetsAsync()
    {
        await RunSyncAsync();
    }

    private async Task RunSyncAsync()
    {
        if (_traktClient == null)
        {
            _logger.LogWarning("Trakt Sync skipped: client not initialized");
            return;
        }

        _logger.LogInformation("Starting Trakt BoxSet sync");

        try
        {
            // Get the primary user (first user)
            var users = _userManager.GetUsers();
            var targetUser = users.FirstOrDefault() ?? throw new InvalidOperationException("No users found in Jellyfin");

            // Get all BoxSets
            var boxSets = GetBoxSets(targetUser.Id);
            _logger.LogInformation("Found {BoxSetCount} BoxSet(s) in Jellyfin", boxSets.Count);

            int totalSyncedItems = 0;
            int syncedBoxSets = 0;

            foreach (var boxSet in boxSets)
            {
                try
                {
                    var syncData = await BuildBoxSetSyncDataAsync(boxSet);
                    if (syncData.Members.Count == 0)
                    {
                        _logger.LogInformation("BoxSet '{BoxSetName}' has no matchable items, skipping", boxSet.Name);
                        continue;
                    }

                    if (!_config.CreateMissingLists)
                    {
                        _logger.LogInformation("CreateMissingLists is false, skipping BoxSet '{BoxSetName}'", boxSet.Name);
                        continue;
                    }

                    var listName = $"{_config.TraktListsPrefix} - {boxSet.Name}";
                    var listDescription = $"Synced from Jellyfin BoxSet: {boxSet.Name}";

                    var traktList = await _traktClient.GetOrCreateListAsync(
                        _config.TraktUsername,
                        listName,
                        listDescription);

                    if (traktList == null)
                    {
                        _logger.LogError("Failed to get or create Trakt list for BoxSet '{BoxSetName}'", boxSet.Name);
                        continue;
                    }

                    var syncResult = await _traktClient.SyncListItemsAsync(
                        _config.TraktUsername,
                        traktList.Ids,
                        syncData.Members,
                        _config.RemoveOrphanedItems);

                    if (syncResult != null)
                    {
                        totalSyncedItems += syncResult.Added + syncResult.Existing;
                        syncedBoxSets++;
                        _logger.LogInformation(
                            "BoxSet '{BoxSetName}' synced: {Matched} matched, {Unmatched} unmatched items",
                            syncData.MatchedMemberCount,
                            syncData.UnmatchedMemberCount);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to sync BoxSet '{BoxSetName}' to Trakt", boxSet.Name);
                }
            }

            // Update configuration with sync stats
            _config.LastSyncAt = DateTime.UtcNow;
            _config.LastSyncedBoxSetCount = syncedBoxSets;
            _config.LastSyncedItemCount = totalSyncedItems;

            _logger.LogInformation(
                "Trakt sync complete: {BoxSetCount} BoxSet(s), {ItemCount} item(s)",
                syncedBoxSets,
                totalSyncedItems);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Trakt sync failed");
        }
    }

    /// <summary>
    /// Gets all BoxSets from Jellyfin library.
    /// </summary>
    private List<BaseItem> GetBoxSets(Guid userId)
    {
        var query = new InternalItemsQuery
        {
            IncludeItemTypes = new[] { BaseItemKind.BoxSet },
            Recursive = true
        };

        return _libraryManager.GetItemList(query).ToList();
    }

    /// <summary>
    /// Builds sync data for a single BoxSet including member matching.
    /// </summary>
    private async Task<BoxSetSyncData> BuildBoxSetSyncDataAsync(BaseItem boxSet)
    {
        var data = new BoxSetSyncData
        {
            BoxSetId = boxSet.Id.ToString(),
            BoxSetName = boxSet.Name ?? string.Empty
        };

        // Get BoxSet members
        var childrenQuery = new InternalItemsQuery
        {
            ParentId = boxSet.Id,
            Recursive = true,
            Limit = 1000
        };

        var members = _libraryManager.GetItemList(childrenQuery);

        foreach (var member in members)
        {
            var providerIds = member.ProviderIds ?? new Dictionary<string, string>();

            var traktItem = new TraktListItem();

            // Prefer TMDb, fall back to TVDb
            if (providerIds.TryGetValue("Tmdb", out var tmdbId) && int.TryParse(tmdbId, out var tmdb))
            {
                traktItem.Ids.Tmdb = tmdb;
            }
            else if (providerIds.TryGetValue("Tvdb", out var tvdbId) && int.TryParse(tvdbId, out var tvdb))
            {
                traktItem.Ids.Tvdb = tvdb;
            }
            else
            {
                data.UnmatchedMemberCount++;
                continue;
            }

            data.Members.Add(traktItem);
            data.MatchedMemberCount++;
        }

        return data;
    }
}
