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

namespace Arcadeia.Services
{
   public interface IDownloadService: IHostedService
   {
      /// <summary>
      /// Has <see cref="Running"/> tell of the URL until disposed of, its look-up included, and
      /// lets its owner cancel it with <see cref="Cancel"/> meanwhile.
      /// </summary>
      DownloadService.Tracking Track(string owner, string url, string path);

      /// <summary>Keeps how the owner's download of the URL into the path ended, for a while.</summary>
      void Remember(string owner, string url, string path, DownloadService.Outcome outcome);

      /// <summary>How the owner's last download of the URL into the path ended, or null when it isn't known.</summary>
      DownloadService.Outcome? Recall(string owner, string url, string path);

      /// <summary>Whether a download of the owner's of the URL into the path is going on.</summary>
      bool Running(string owner, string url, string path);

      /// <summary>Cancels the owner's downloads of the URL into the path, unless it's too late for them.</summary>
      DownloadService.Cancellation Cancel(string owner, string url, string path);

      /// <summary>Whether a download is being made to the file.</summary>
      bool IsFileClaimed(string fullPath);

      /// <summary>Claims the file for a download until disposed of, or null when another download has it.</summary>
      IDisposable? ClaimFile(string fullPath);

      /// <summary>Claims the page for a download of its owner until disposed of, or null when another download of theirs has it.</summary>
      IDisposable? ClaimPage(string owner, string url);
      Task<string?> DownloadMediaFileAsync(string url, string path, IProgress<string>? progress = null, string template = "%(title)s.%(ext)s", CancellationToken cancellationToken = default);
      Task<DownloadService.MediaInfo?> GetMediaInfoAsync(string url, string template = "%(title)s.%(ext)s", CancellationToken cancellationToken = default);
   }
}