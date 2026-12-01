using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.TraktSync.Models;

/// <summary>
/// Represents a Trakt list item to be synced.
/// </summary>
public class TraktListItem
{
    public TraktIds Ids { get; set; } = new();
}

/// <summary>
/// ID mappings for a Trakt item.
/// </summary>
public class TraktIds
{
    public int? Tmdb { get; set; }
    public int? Tvdb { get; set; }
}

/// <summary>
/// Request body for creating/updating a Trakt list.
/// </summary>
public class TraktListRequest
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("privacy")]
    public string Privacy { get; set; } = "public";

    [JsonPropertyName("display_numbers")]
    public bool DisplayNumbers { get; set; }

    [JsonPropertyName("allow_comments")]
    public bool AllowComments { get; set; } = true;

    [JsonPropertyName("sort_by")]
    public string SortBy { get; set; } = "rank";

    [JsonPropertyName("sort_how")]
    public string SortHow { get; set; } = "asc";
}

/// <summary>
/// IDs returned for a Trakt list.
/// </summary>
public class TraktListIds
{
    [JsonPropertyName("trakt")]
    public int Trakt { get; set; }

    [JsonPropertyName("slug")]
    public string Slug { get; set; } = string.Empty;
}

/// <summary>
/// Response from Trakt API for a list.
/// </summary>
public class TraktListResponse
{
    [JsonPropertyName("ids")]
    public TraktListIds Ids { get; set; } = new();

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("slug")]
    public string Slug { get; set; } = string.Empty;

    [JsonPropertyName("item_count")]
    public int ItemCount { get; set; }
}

/// <summary>
/// Per-media-type counts returned by Trakt sync endpoints.
/// </summary>
public class TraktCountSet
{
    [JsonPropertyName("movies")]
    public int Movies { get; set; }

    [JsonPropertyName("shows")]
    public int Shows { get; set; }

    [JsonPropertyName("seasons")]
    public int Seasons { get; set; }

    [JsonPropertyName("episodes")]
    public int Episodes { get; set; }
}

/// <summary>
/// Response from the Trakt list items sync endpoint.
/// </summary>
public class TraktSyncResponse
{
    [JsonPropertyName("added")]
    public TraktCountSet Added { get; set; } = new();

    [JsonPropertyName("existing")]
    public TraktCountSet Existing { get; set; } = new();

    [JsonPropertyName("deleted")]
    public TraktCountSet Deleted { get; set; } = new();

    /// <summary>
    /// Gets the number of movies and shows that were added or already existed.
    /// </summary>
    public int AddedOrExisting => Added.Movies + Added.Shows + Existing.Movies + Existing.Shows;
}

/// <summary>
/// IDs of a media item on Trakt.
/// </summary>
public class TraktMediaIds
{
    [JsonPropertyName("trakt")]
    public int? Trakt { get; set; }

    [JsonPropertyName("tmdb")]
    public int? Tmdb { get; set; }

    [JsonPropertyName("tvdb")]
    public int? Tvdb { get; set; }
}

/// <summary>
/// IDs of the authenticated Trakt user.
/// </summary>
public class TraktUserIds
{
    [JsonPropertyName("slug")]
    public string Slug { get; set; } = string.Empty;
}

/// <summary>
/// Profile of the authenticated Trakt user.
/// </summary>
public class TraktUserProfile
{
    [JsonPropertyName("username")]
    public string Username { get; set; } = string.Empty;

    [JsonPropertyName("ids")]
    public TraktUserIds Ids { get; set; } = new();
}

/// <summary>
/// A movie or show as returned by the Trakt list items endpoint.
/// </summary>
public class TraktMediaObject
{
    [JsonPropertyName("ids")]
    public TraktMediaIds Ids { get; set; } = new();
}
/// <summary>
/// An item in a Trakt list.
/// </summary>
public class TraktListItemResponse
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("movie")]
    public TraktMediaObject? Movie { get; set; }

    [JsonPropertyName("show")]
    public TraktMediaObject? Show { get; set; }
}

/// <summary>
/// Represents a Jellyfin BoxSet with its members for syncing.
/// </summary>
public class BoxSetSyncData
{
    public string BoxSetId { get; set; } = string.Empty;
    public string BoxSetName { get; set; } = string.Empty;
    public List<TraktListItem> Members { get; set; } = new();
    public int MatchedMemberCount { get; set; }
    public int UnmatchedMemberCount { get; set; }
}
