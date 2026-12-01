using System;
using System.Collections.Generic;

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
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool Privacy { get; set; } = false; // false = public
    public bool DisplayNumbers { get; set; } = false;
    public bool AllowComments { get; set; } = true;
    public bool SortByRank { get; set; } = true;
    public bool SortHow { get; set; } = true; // true = rank, false = title
}

/// <summary>
/// Response from Trakt API for a list.
/// </summary>
public class TraktListResponse
{
    public int Ids { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public int ItemCount { get; set; }
}

/// <summary>
/// Response from Trakt sync endpoint.
/// </summary>
public class TraktSyncResponse
{
    public int Added { get; set; }
    public int Deleted { get; set; }
    public int Existing { get; set; }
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
