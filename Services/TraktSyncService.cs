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

        // Trakt sits behind Cloudflare, which rejects requests that have no User-Agent.
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("Jellyfin.Plugin.TraktSync/1.0.5");
        _httpClient.DefaultRequestHeaders.Add("trakt-api-version", ApiVersion);
        _httpClient.DefaultRequestHeaders.Add("trakt-api-key", clientId);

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

    private string? _resolvedUserSlug;

    /// <summary>
    /// Resolves the identifier Trakt accepts in /users/{id}/... paths.
    /// A Trakt username is not always a valid path identifier (for example
    /// "nasets_70391f" does not work while its slug "nasets-70391f" does),
    /// so resolve it once from the authenticated profile.
    /// </summary>
    public async Task<string> ResolveUserSlugAsync(CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(_resolvedUserSlug))
        {
            return _resolvedUserSlug;
        }

        try
        {
            var profile = await _httpClient.GetFromJsonAsync<TraktUserProfile>("/users/me", cancellationToken);
            if (!string.IsNullOrWhiteSpace(profile?.Ids?.Slug))
            {
                _resolvedUserSlug = profile.Ids.Slug;
                return _resolvedUserSlug;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not resolve the Trakt user slug; using the authenticated user");
        }

        _resolvedUserSlug = "me";
        return _resolvedUserSlug;
    }

    /// <summary>
    /// Gets the Trakt user settings including personal-list limits.
    /// </summary>
    public async Task<TraktUserSettings?> GetUserSettingsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await _httpClient.GetFromJsonAsync<TraktUserSettings>("/users/settings", cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not fetch Trakt user settings");
            return null;
        }
    }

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
        bool createIfMissing = true,
        CancellationToken cancellationToken = default)
    {
        // Try to find existing list
        var existingList = await FindListByNameAsync(username, listName, cancellationToken);
        if (existingList != null)
        {
            _logger.LogInformation("Found existing Trakt list: {ListName} (ID: {ListId})", listName, existingList.Ids.Trakt);
            return existingList;
        }

        if (!createIfMissing)
        {
            _logger.LogInformation("Trakt list '{ListName}' does not exist and CreateMissingLists is disabled", listName);
            return null;
        }

        // Create new list
        var createRequest = new TraktListRequest
        {
            Name = listName,
            Description = description,
            Privacy = "public",
            DisplayNumbers = false,
            AllowComments = true,
            SortBy = "rank",
            SortHow = "asc"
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
        _logger.LogInformation("Created Trakt list: {ListName} (ID: {ListId})", listName, createdList?.Ids.Trakt);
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
        // so page through the user's lists and match by name or slug.
        var slug = Slugify(listName);
        var page = 1;

        while (true)
        {
            using var response = await _httpClient.GetAsync(
                $"/users/{username}/lists?page={page}&limit=100",
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogError(
                    "Failed to read Trakt lists for user '{User}': {StatusCode} {Error}",
                    username,
                    response.StatusCode,
                    errorContent);
                return null;
            }

            var lists = await response.Content.ReadFromJsonAsync<List<TraktListResponse>>(cancellationToken: cancellationToken);
            if (lists == null)
            {
                return null;
            }

            var match = lists.FirstOrDefault(l =>
                string.Equals(l.Name, listName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(l.Slug, slug, StringComparison.OrdinalIgnoreCase));

            if (match != null)
            {
                return match;
            }

            if (!response.Headers.TryGetValues("X-Pagination-Page-Count", out var pageCountValues)
                || !int.TryParse(pageCountValues.FirstOrDefault(), out var pageCount)
                || page >= pageCount)
            {
                return null;
            }

            page++;
        }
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
            $"/users/{username}/lists/{listId}/items",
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
            "Synced {ItemCount} items to Trakt list {ListId}: Added={Added}, Existing={Existing}",
            items.Count,
            listId,
            syncResponse?.Added.Movies + syncResponse?.Added.Shows,
            syncResponse?.Existing.Movies + syncResponse?.Existing.Shows);

        if (removeOrphaned && syncResponse != null)
        {
            await RemoveOrphanedItemsAsync(username, listId, items, cancellationToken);
        }

        return syncResponse;
    }

    /// <summary>
    /// Removes list items that are no longer part of the Jellyfin BoxSet.
    /// </summary>
    private async Task RemoveOrphanedItemsAsync(
        string username,
        int listId,
        List<TraktListItem> desiredItems,
        CancellationToken cancellationToken)
    {
        List<TraktListItemResponse>? currentItems;
        try
        {
            currentItems = await _httpClient.GetFromJsonAsync<List<TraktListItemResponse>>(
                $"/users/{username}/lists/{listId}/items/movie,show",
                cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read items from Trakt list {ListId}; skipping orphan removal", listId);
            return;
        }

        if (currentItems == null || currentItems.Count == 0)
        {
            return;
        }

        var desiredMovies = desiredItems
            .Where(i => i.Ids.Tmdb.HasValue)
            .Select(i => i.Ids.Tmdb!.Value)
            .ToHashSet();
        var desiredShows = desiredItems
            .Where(i => i.Ids.Tvdb.HasValue)
            .Select(i => i.Ids.Tvdb!.Value)
            .ToHashSet();

        var orphanedMovies = currentItems
            .Where(i => string.Equals(i.Type, "movie", StringComparison.OrdinalIgnoreCase))
            .Select(i => i.Movie?.Ids.Tmdb)
            .Where(id => id.HasValue && !desiredMovies.Contains(id.Value))
            .Select(id => id!.Value)
            .ToList();

        var orphanedShows = currentItems
            .Where(i => string.Equals(i.Type, "show", StringComparison.OrdinalIgnoreCase))
            .Select(i => i.Show?.Ids.Tvdb)
            .Where(id => id.HasValue && !desiredShows.Contains(id.Value))
            .Select(id => id!.Value)
            .ToList();

        if (orphanedMovies.Count == 0 && orphanedShows.Count == 0)
        {
            return;
        }

        var removeRequest = new
        {
            movies = orphanedMovies.Select(tmdb => new { ids = new { tmdb } }).ToList(),
            shows = orphanedShows.Select(tvdb => new { ids = new { tvdb } }).ToList()
        };

        var response = await _httpClient.PostAsJsonAsync(
            $"/users/{username}/lists/{listId}/items/remove",
            removeRequest,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var errorContent = await response.Content.ReadAsStringAsync(cancellationToken);
            _logger.LogError(
                "Failed to remove orphaned items from Trakt list {ListId}: {StatusCode} {Error}",
                listId,
                response.StatusCode,
                errorContent);
            return;
        }

        _logger.LogInformation(
            "Removed {MovieCount} movie(s) and {ShowCount} show(s) from Trakt list {ListId}",
            orphanedMovies.Count,
            orphanedShows.Count,
            listId);
    }

    /// <summary>
    /// Gets all personal lists for the given user.
    /// </summary>
    public async Task<List<TraktListResponse>?> GetUserListsAsync(
        string username,
        CancellationToken cancellationToken = default)
    {
        var lists = new List<TraktListResponse>();
        var page = 1;

        while (true)
        {
            using var response = await _httpClient.GetAsync(
                $"/users/{username}/lists?page={page}&limit=100",
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogError(
                    "Failed to read Trakt lists for user '{User}': {StatusCode} {Error}",
                    username,
                    response.StatusCode,
                    errorContent);
                return null;
            }

            var pageLists = await response.Content.ReadFromJsonAsync<List<TraktListResponse>>(cancellationToken: cancellationToken);
            if (pageLists == null || pageLists.Count == 0)
            {
                break;
            }

            lists.AddRange(pageLists);

            if (!response.Headers.TryGetValues("X-Pagination-Page-Count", out var pageCountValues)
                || !int.TryParse(pageCountValues.FirstOrDefault(), out var pageCount)
                || page >= pageCount)
            {
                break;
            }

            page++;
        }

        return lists;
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

        // Run once shortly after startup/config change, then on the configured interval.
        _syncTimer = new System.Threading.Timer(
            _ => RunSyncAsync().GetAwaiter().GetResult(),
            null,
            TimeSpan.FromSeconds(30),
            TimeSpan.FromMinutes(_config.SyncIntervalMinutes));

        _logger.LogInformation(
            "Trakt Sync will run in 30 seconds, then every {Interval} minutes",
            _config.SyncIntervalMinutes);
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
            // Fetch Trakt account limits
            var settings = await _traktClient.GetUserSettingsAsync();
            var listLimit = settings?.Limits?.List?.Count ?? 0;
            _config.TraktListLimit = listLimit;

            // Get the primary user (first user)
            var users = _userManager.GetUsers();
            var targetUser = users.FirstOrDefault() ?? throw new InvalidOperationException("No users found in Jellyfin");

            // Get all BoxSets
            var allBoxSets = GetBoxSets(targetUser.Id);
            _logger.LogInformation("Found {BoxSetCount} BoxSet(s) in Jellyfin", allBoxSets.Count);

            // Filter BoxSets based on configuration
            var boxSets = allBoxSets;
            if (!_config.SyncAllBoxSets && _config.SelectedBoxSetIds.Count > 0)
            {
                var selectedIds = _config.SelectedBoxSetIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
                boxSets = allBoxSets.Where(b => selectedIds.Contains(b.Id.ToString())).ToList();
                _logger.LogInformation("SyncAllBoxSets is false; {FilteredCount} of {TotalCount} BoxSets selected", boxSets.Count, allBoxSets.Count);
            }

            var syncUser = await _traktClient.ResolveUserSlugAsync();
            _logger.LogInformation("Syncing to Trakt user '{TraktUser}'", syncUser);

            // Count existing Trakt lists to track quota
            var existingLists = await _traktClient.GetUserListsAsync(syncUser);
            int currentListCount = existingLists?.Count ?? 0;
            _config.TraktListCount = currentListCount;
            _logger.LogInformation("Current Trakt list count: {Count}/{Limit}", currentListCount, listLimit);

            int totalSyncedItems = 0;
            int syncedBoxSets = 0;
            var quotaErrors = new List<string>();

            foreach (var boxSet in boxSets)
            {
                try
                {
                    // Check quota before creating a new list
                    if (_config.CreateMissingLists && listLimit > 0 && currentListCount >= listLimit)
                    {
                        var msg = $"Trakt personal-list limit reached ({currentListCount}/{listLimit}). BoxSet '{boxSet.Name}' was not synced.";
                        _logger.LogWarning(msg);
                        quotaErrors.Add(msg);
                        continue;
                    }

                    var syncData = await BuildBoxSetSyncDataAsync(boxSet);
                    if (syncData.Members.Count == 0)
                    {
                        _logger.LogInformation("BoxSet '{BoxSetName}' has no matchable items, skipping", boxSet.Name);
                        continue;
                    }

                    if (!_config.CreateMissingLists)
                    {
                        _logger.LogInformation("CreateMissingLists is false; existing lists will still be updated");
                    }

                    var listName = string.IsNullOrWhiteSpace(_config.TraktListsPrefix)
                        ? boxSet.Name
                        : $"{_config.TraktListsPrefix} - {boxSet.Name}";
                    var listDescription = $"Synced from Jellyfin BoxSet: {boxSet.Name}";

                    var traktList = await _traktClient.GetOrCreateListAsync(
                        syncUser,
                        listName,
                        listDescription,
                        _config.CreateMissingLists);

                    if (traktList == null)
                    {
                        _logger.LogError("Failed to get or create Trakt list for BoxSet '{BoxSetName}'", boxSet.Name);
                        continue;
                    }

                    var syncResult = await _traktClient.SyncListItemsAsync(
                        syncUser,
                        traktList.Ids.Trakt,
                        syncData.Members,
                        _config.RemoveOrphanedItems);

                    if (syncResult != null)
                    {
                        totalSyncedItems += syncResult.AddedOrExisting;
                        syncedBoxSets++;
                        currentListCount++;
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

            _config.TraktListCount = currentListCount;
            _config.LastSyncError = string.Join("; ", quotaErrors);

            // Update configuration with sync stats
            _config.LastSyncAt = DateTime.UtcNow;
            _config.LastSyncedBoxSetCount = syncedBoxSets;
            _config.LastSyncedItemCount = totalSyncedItems;
            Plugin.Instance?.SaveConfiguration();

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
