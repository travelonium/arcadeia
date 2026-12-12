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

using Arcadeia.Configuration;
using Arcadeia.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace Arcadeia.Services
{
    /// <summary>
    /// Tells the clients what goes on. Each user is told of their own library alone, and
    /// everyone of everything on a public instance, where there are no users.
    /// </summary>
    public class NotificationService(IHubContext<SignalRHub> hubContext, IOptions<Settings> settings)
    {
        private readonly IHubContext<SignalRHub> _hubContext = hubContext;

        private readonly bool _enabled = settings.Value.Security.Authentication.Enabled;

        /// <summary>The clients of a user, or all of them on a public instance.</summary>
        private IClientProxy To(string? user)
        {
            if (!_enabled) return _hubContext.Clients.All;

            // nobody's told of a library that's nobody's yet
            return (user is null) ? _hubContext.Clients.Clients([]) : _hubContext.Clients.User(user);
        }

        /// <summary>The clients of the admins, who alone are told of what's of the whole instance.</summary>
        private IClientProxy Admins => _enabled ? _hubContext.Clients.Group(SignalRHub.Admins) : _hubContext.Clients.All;

        public async Task ShowUploadProgressAsync(string? user, string item, string fullPath, float progress)
        {
            await To(user).SendAsync("ShowUploadProgress", item, fullPath, progress);
        }

        public async Task ShowUpdateProgressAsync(string uuid, string title, string item, int index, int total)
        {
            await Admins.SendAsync("ShowUpdateProgress", uuid, title, item, index, total);
        }

        public async Task UpdateCancelledAsync(string uuid, string title)
        {
            await Admins.SendAsync("UpdateCancelled", uuid, title);
        }

        public async Task ShowScanProgressAsync(string? user, string uuid, string title, string path, string item, int index, int total)
        {
            await To(user).SendAsync("ShowScanProgress", uuid, title, path, item, index, total);
        }

        public async Task ScanCancelledAsync(string? user, string uuid, string title, string path)
        {
            await To(user).SendAsync("ScanCancelled", uuid, title, path);
        }

        /// <summary>
        /// Tells that where the transcription of a video is at has changed, by its Id alone:
        /// whoever shows it asks for the rest.
        /// </summary>
        public async Task TranscriptionChangedAsync(string? user, string id)
        {
            await To(user).SendAsync("TranscriptionChanged", id);
        }

        public async Task RefreshAsync(string? user, string path)
        {
            await To(user).SendAsync("Refresh", path);
        }

        /// <summary>Tells everyone who's told of anything to show their library anew.</summary>
        public async Task RefreshAllAsync(string path)
        {
            await _hubContext.Clients.All.SendAsync("Refresh", path);
        }
    }
}
