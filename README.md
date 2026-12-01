# Jellyfin.Plugin.TraktSync

Jellyfin plugin that syncs BoxSets as Trakt lists.

## Overview

This plugin synchronizes Jellyfin BoxSets (custom collections) to Trakt lists, allowing your collections to be visible across all Stremio clients and devices through AIOMetadata's Trakt integration.

## Features

- Sync Jellyfin BoxSets to Trakt lists
- Automatic scheduled sync (configurable interval)
- Manual sync on demand
- OAuth 2.0 token management with refresh support
- Configurable via Jellyfin dashboard web UI
- Maps items via TMDb/TVDb IDs
- Optional prefix for Trakt list names

## Installation

1. Build the plugin:
   ```bash
   dotnet build -c Release
   ```

2. Copy the output DLL to your Jellyfin plugins directory:
   ```bash
   cp bin/Release/net10.0/Jellyfin.Plugin.TraktSync.dll /path/to/jellyfin/config/data/plugins/TraktSync/
   ```

3. Restart Jellyfin.

4. Configure the plugin via the Jellyfin dashboard:
   - Go to Plugins → Trakt Sync
   - Enter your Trakt API credentials
   - Enable automatic sync

## Trakt API Setup

1. Go to [Trakt OAuth Applications](https://trakt.tv/oauth/applications/new)
2. Create a new application:
   - **App Name**: Jellyfin Trakt Sync
   - **Redirect URI**: `urn:ietf:wg:oauth:2.0:oob`
   - **Website**: (optional)
3. Copy the Client ID and Client Secret into the plugin settings
4. Complete the OAuth flow to get an Access Token and Refresh Token

## Configuration

| Setting | Description |
|---------|-------------|
| Client ID | Trakt OAuth2 client ID |
| Client Secret | Trakt OAuth2 client secret |
| Access Token | OAuth access token (from OAuth flow) |
| Refresh Token | OAuth refresh token (for token refresh) |
| Trakt Username | Username that owns the lists |
| Enable automatic sync | Run sync on a schedule |
| Sync Interval (minutes) | How often to sync (default: 1440 / 24h) |
| Create missing Trakt lists | Create Trakt lists for new BoxSets |
| Remove orphaned items | Remove items no longer in BoxSets |
| List Name Prefix | Prefix for Trakt list names (default: "Jellyfin") |

## How It Works

1. Reads all BoxSets from your Jellyfin library
2. For each BoxSet, gets its members and their TMDb/TVDb IDs
3. Creates (or updates) a corresponding Trakt list
4. Adds list items to Trakt using the mapped IDs
5. Runs on a configurable schedule or on demand

## Requirements

- Jellyfin 12.x
- .NET 10 runtime
- Trakt API account with OAuth application

## License

MIT
