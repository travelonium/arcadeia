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

using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Arcadeia.Configuration;
using Arcadeia.Solr;
using SolrNet;

namespace Arcadeia.Services
{
   public class ScannerService(IServiceProvider services,
                               IMediaLibraryProvider libraries,
                               ILogger<ScannerService> logger,
                               IBackgroundTaskQueue taskQueue,
                               NotificationService notificationService,
                               IOptionsMonitor<ScannerSettings> settings,
                               IHostApplicationLifetime applicationLifetime) : IScannerService
   {
      private Timer? _periodicScanTimer;
      private static Task? _backgroundTaskProcessor;
      private readonly SemaphoreSlim _semaphore = new(1, 1);
      private readonly IServiceProvider _services = services;
      private readonly ILogger<ScannerService> _logger = logger;
      private readonly IMediaLibraryProvider _libraries = libraries;
      private readonly IBackgroundTaskQueue _taskQueue = taskQueue;
      private CancellationTokenSource _cancellationTokenSource = new();
      private readonly Dictionary<string, FileSystemWatcher> _watchers = [];
      private readonly IOptionsMonitor<ScannerSettings> _settings = settings;
      private readonly NotificationService _notificationService = notificationService;
      private readonly IHostApplicationLifetime _applicationLifetime = applicationLifetime;

      public bool Scanning
      {
         get;
         set;
      } = false;

      public bool Cleaning
      {
         get;
         set;
      } = false;

      /// <summary>
      /// The folders of a library to be scanned for changes that are mounted or exist.
      /// </summary>
      private static List<string> AvailableFolders(IMediaLibrary library) => [.. library.Folders.Scanned.Where(Directory.Exists)];

      /// <summary>
      /// The folders of a library to be watched for changes that are mounted or exist.
      /// </summary>
      private static List<string> AvailableWatchedFolders(IMediaLibrary library) => [.. library.Folders.Watched.Where(Directory.Exists)];

      /// <summary>All the folders of a library that are mounted or exist.</summary>
      private static List<string> AvailableRoots(IMediaLibrary library) => [.. AvailableFolders(library).Concat(AvailableWatchedFolders(library)).Distinct(StringComparer.Ordinal)];

      /// <summary>
      /// What a job of a library is queued by, so that the same folder of two libraries is
      /// scanned for each of them.
      /// </summary>
      private static string Key(IMediaLibrary library, string name) => $"{library.Core}|{name}";

      /// <summary>Whether a library is still there, which it isn't once its user is deleted.</summary>
      private bool Open(IMediaLibrary library) => ReferenceEquals(_libraries.For(library.Core), library);

      public List<FileSystemMount> Mounts => throw new NotImplementedException();

      public Task StartAsync(CancellationToken cancellationToken)
      {
         _cancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(_applicationLifetime.ApplicationStopping, cancellationToken);

         _logger.LogInformation("Starting Scanner Service...");

         StartWatching();

         InsertRoots();

         // Start the startup scanning task if necessary.
         if (_settings.CurrentValue.StartupScan)
         {
            _logger.LogInformation("Starting Startup Scanning...");

            foreach (var library in _libraries.All)
            {
               foreach (var folder in AvailableRoots(library))
               {
                  // Queue the folder startup folder scan.
                  _taskQueue.Queue(Key(library, folder), cancellationToken =>
                  {
                     string uuid = System.Guid.NewGuid().ToString();
                     return Task.Run(() => ScanAsync(uuid, library, folder, "Startup", _cancellationTokenSource.Token), _cancellationTokenSource.Token);
                  });
               }
            }
         }

         // Schedule the periodic scanning task if necessary.
         if (_settings.CurrentValue.PeriodicScanIntervalMilliseconds > 0)
         {
            _logger.LogInformation("Configuring Periodic Scanning...");

            _periodicScanTimer = new Timer(state =>
            {
               foreach (var library in _libraries.All)
               {
                  foreach (var folder in AvailableFolders(library))
                  {
                     // Queue the folder periodic scan.
                     _taskQueue.Queue(Key(library, folder), cancellationToken =>
                     {
                        string uuid = System.Guid.NewGuid().ToString();

                        return Task.Run(() => ScanAsync(uuid, library, folder, "Periodic", _cancellationTokenSource.Token), _cancellationTokenSource.Token);
                     });
                  }
               }
            }, null, _settings.CurrentValue.PeriodicScanIntervalMilliseconds, _settings.CurrentValue.PeriodicScanIntervalMilliseconds);
         }

         // Start the startup cleanup task if necessary.
         if (_settings.CurrentValue.StartupCleanup)
         {
            // Queue the startup cleanup task.
            _taskQueue.Queue("Startup Cleanup", cancellationToken =>
            {
               string uuid = System.Guid.NewGuid().ToString();

               return Task.Run(() => CleanupAsync(uuid, _cancellationTokenSource.Token), _cancellationTokenSource.Token);
            });

            _logger.LogInformation("Startup Cleanup Queued.");
         }

         // Start the background task processor.
         _backgroundTaskProcessor = Task.Run(async () => await BackgroundTaskProcessorAsync(_cancellationTokenSource.Token), _cancellationTokenSource.Token);

         _logger.LogInformation("Scanner Service Started.");

         return Task.CompletedTask;
      }

      public async Task StopAsync(CancellationToken cancellationToken)
      {
         _logger.LogInformation("Stopping Scanner Service...");

         _cancellationTokenSource.Cancel();

         if (_backgroundTaskProcessor == null)
         {
            throw new Exception("Background Task Processor Not Initialized.");
         }

         await _backgroundTaskProcessor.WaitAsync(cancellationToken);

         StopWatching();
         _taskQueue.Clear();
         _periodicScanTimer?.Dispose();

         _logger.LogInformation("Scanner Service Stopped.");
      }

      /// <summary>
      /// Watches the folders that are watched of all the libraries, each of them once however
      /// many libraries it's in.
      /// </summary>
      private void StartWatching()
      {
         foreach (string folder in _libraries.All.SelectMany(library => library.Folders.Watched).Distinct(StringComparer.Ordinal))
         {
            if (_watchers.ContainsKey(folder)) continue;

            if (!Directory.Exists(folder))
            {
               _logger.LogWarning("Watched Folder Unavailable: {}", folder);

               continue;
            }

            try
            {
               var watcher = new FileSystemWatcher
               {
                  // Set the watched path.
                  Path = folder,

                  // Include the subdirectories.
                  IncludeSubdirectories = true,

                  // Configure the filters.
                  NotifyFilter = NotifyFilters.CreationTime
                               | NotifyFilters.LastWrite
                               | NotifyFilters.FileName
                  //           | NotifyFilters.DirectoryName
               };

               // Add event handlers.
               watcher.Error += OnError;
               watcher.Created += OnCreated;
               watcher.Changed += OnChanged;
               watcher.Deleted += OnChanged;
               watcher.Renamed += OnRenamed;

               // Begin watching.
               watcher.EnableRaisingEvents = true;

               // Add the watcher to the list of watchers.
               _watchers.Add(folder, watcher);

               _logger.LogInformation("Started Watching: {}", folder);
            }
            catch (Exception e)
            {
               _logger.LogWarning("Failed To Watch: {}, Because: {}", folder, e.Message);
            }
         }
      }

      private void StopWatching()
      {
         foreach (var watcher in _watchers.Values)
         {
            try
            {
               watcher.Dispose();
            }
            catch (Exception)
            {
            }
         }

         _watchers.Clear();
      }

      /// <summary>
      /// Adds the folders being watched or scanned to their libraries if they haven't been yet.
      /// </summary>
      private void InsertRoots()
      {
         foreach (var library in _libraries.All)
         {
            foreach (var folder in AvailableRoots(library))
            {
               try
               {
                  using MediaFolder _ = library.InsertMediaFolder(folder);
               }
               catch (Exception e)
               {
                  _logger.LogWarning("Failed To Insert Folder: {}, Because: {}", folder, e.Message);
                  _logger.LogDebug("{}", e.ToString());
               }
            }
         }
      }

      public void Refresh()
      {
         lock (_watchers)
         {
            // The folders that are no longer of any library are watched no more
            var watched = _libraries.All.SelectMany(library => library.Folders.Watched).ToHashSet(StringComparer.Ordinal);

            foreach (var folder in _watchers.Keys.Where(folder => !watched.Contains(folder)).ToList())
            {
               _watchers[folder].Dispose();
               _watchers.Remove(folder);

               _logger.LogInformation("Stopped Watching: {}", folder);
            }

            StartWatching();
         }

         InsertRoots();
      }

      private async Task BackgroundTaskProcessorAsync(CancellationToken cancellationToken)
      {
         _logger.LogInformation("Scanner Service Background Task Processor Started.");

         while (!cancellationToken.IsCancellationRequested)
         {
            try
            {
               var task = await _taskQueue.DequeueAsync(cancellationToken);

               try
               {
                  await task(cancellationToken);
               }
               catch (Exception e)
               {
                  _logger.LogError(e, "Error Executing: {}", nameof(task));
               }
            }
            catch (OperationCanceledException)
            {
               break;
            }
         }

         _logger.LogInformation("Scanner Service Background Task Processor Stopped.");
      }

      public async Task ScanAsync(string uuid, IMediaLibrary library, string path, string type, CancellationToken cancellationToken, string? asked = null)
      {
         // The library of a user who's been deleted since is scanned no more
         if (!Open(library)) return;

         string? owner = library.Folders.Owner;

         Scanning = true;
         var watch = new Stopwatch();
         var patterns = _settings.CurrentValue.IgnoredPatterns.Select(pattern => new Regex(pattern, RegexOptions.IgnoreCase)).ToList();

         var fileSystemService = _services.GetService<IFileSystemService>();
         if ((fileSystemService != null) && fileSystemService.Mounts.Any(mount => path.StartsWith(mount.Folder) && !mount.Available))
         {
            _logger.LogWarning("{} Scanning Cancelled: {}", type, path);

            Scanning = false;

            return;
         }

         _logger.LogInformation("{} Scanning Started: {}", type, path);

         watch.Start();

         try
         {
            _logger.LogInformation("Enumerating Files...");

            // What an upload or a URL download is put together in isn't scanned, and is removed once
            // it's been left behind, e.g. by a restart, as nothing else ever would
            var staging = new System.Collections.Concurrent.ConcurrentDictionary<string, byte>(StringComparer.Ordinal);

            var files = UploadStaging.Without(new DirectoryInfo(path).EnumerateFiles("*.*", SearchOption.AllDirectories), staging)
                                               .AsParallel()
                                               .WithCancellation(cancellationToken)
                                               .OrderBy(file =>
                                               {
                                                  try
                                                  {
                                                     return file.LastWriteTime;
                                                  }
                                                  catch (ArgumentOutOfRangeException)
                                                  {
                                                     return DateTime.MinValue;
                                                  }
                                               })
                                               .Select(file => file.FullName)
                                               .ToList();

            var ytDlp = _services.GetService<IOptionsMonitor<Settings>>()?.CurrentValue.YtDlp;

            UploadStaging.Sweep(staging.Keys.Where(library.Contains), UploadStaging.MaxAge((long)(ytDlp?.DownloadTimeoutSeconds ?? 0) + (ytDlp?.LookupTimeoutSeconds ?? 0)), _logger);

            _logger.LogDebug("Counting Files...");

            // What's gone from the folder is told before any of it is scanned, so the progress is
            // out of all there is to do, and is removed once the files that are there are scanned
            // What's in the home of another user is theirs alone, whichever folder the homes are in
            files = [.. files.Where(library.Contains)];

            var removals = Missing(library, path, type, files, asked);

            int index = -1;
            int total = files.Count + removals.Count;

            _logger.LogInformation("Scanning {} Files...", files.Count);

            // Use SemaphoreSlim to control concurrency for async tasks
            var semaphore = new SemaphoreSlim(_settings.CurrentValue.ParallelScannerTasks);
            var tasks = new List<Task>();

            foreach (var file in files)
            {
               cancellationToken.ThrowIfCancellationRequested();

               await semaphore.WaitAsync(cancellationToken);

               var task = Task.Run(async () =>
               {
                  try
                  {
                     var name = Path.GetFileName(file);
                     int currentIndex = Interlocked.Increment(ref index);

                     // Inform the client(s) of the current progress
                     await _notificationService.ShowScanProgressAsync(owner, uuid, $"{type} Scanning", path, file, currentIndex, total);

                     cancellationToken.ThrowIfCancellationRequested();

                     if (!Open(library)) return;

                     // Should the file name be ignored
                     foreach (Regex pattern in patterns)
                     {
                        if (pattern.IsMatch(file) || pattern.IsMatch(name))
                        {
                           _logger.LogTrace("File Ignored: {}", file);

                           return;
                        }
                     }

                     try
                     {
                        // It may have been hidden from the user since the scan started
                        if (!library.Contains(file)) return;

                        _logger.LogDebug("Processing File {} / {}: {}", currentIndex + 1, total, file);

                        // Add the file to the MediaLibrary
                        using var newMediaFile = library.InsertMediaFile(file);
                     }
                     catch (Exception e)
                     {
                        _logger.LogWarning("Failed To Insert: {}, Because: {}", file, e.Message);
                        _logger.LogDebug("{}", e.ToString());
                     }
                  }
                  finally
                  {
                     semaphore.Release();
                  }
               }, CancellationToken.None);

               tasks.Add(task);
            }

            // Wait for all tasks to complete
            await Task.WhenAll(tasks);

            cancellationToken.ThrowIfCancellationRequested();

            // Only a folder that was gone through to its end is cleared of what's gone from it
            await RemoveAsync(library, removals, item => _notificationService.ShowScanProgressAsync(owner, uuid, $"{type} Scanning", path, item, Interlocked.Increment(ref index), total), cancellationToken);

            // What's hidden from the user is taken out once more, should any of it have been left
            // in or have found its way back: a file that was being added as it was hidden, or an
            // index that couldn't be reached then.
            foreach (var hidden in library.Folders.Hidden)
            {
               library.Index.DeleteAt(hidden);
            }

            library.ClearCache();

            watch.Stop();

            // Inform the client(s) of the need to refresh
            await _notificationService.RefreshAsync(owner, path);
         }
         catch (OperationCanceledException)
         {
            _logger.LogInformation("{} Scanning Was Cancelled.", type);

            // Inform the client(s) of the cancellation
            await _notificationService.ScanCancelledAsync(owner, uuid, String.Format("{0} Scanning Cancelled", type), path);
         }
         catch (DirectoryNotFoundException)
         {
            _logger.LogWarning("Path Unavailable: {}", path);
         }
         catch (UnauthorizedAccessException e)
         {
            _logger.LogWarning("{} Scanning Failed: {}, Because: {}", type, path, e.Message);
         }
         catch (Exception e)
         {
            _logger.LogError("Unexpected Error While {} Scanning: {}", type, e.Message);
            _logger.LogDebug("{}", e.ToString());
         }
         finally
         {
            watch.Stop();
         }

         Scanning = false;
         var ts = watch.Elapsed;
         _logger.LogInformation("{} Scanning {}: {}", type, path, cancellationToken.IsCancellationRequested ? "Cancelled" : "Finished");
         _logger.LogInformation("Took {} Days, {} Hours, {} Minutes, {} Seconds.", ts.Days, ts.Hours, ts.Minutes, ts.Seconds);
      }

      public async Task RestartAsync(CancellationToken cancellationToken)
      {
         _logger.LogInformation("Restarting Scanner Service...");

         // Ensure only one restart happens at a time.
         await _semaphore.WaitAsync(cancellationToken);

         try
         {
            // Stop the service
            await StopAsync(cancellationToken);

            // Start the service
            await StartAsync(cancellationToken);

            _logger.LogInformation("Scanner Service Restarted.");
         }
         catch (Exception ex)
         {
            _logger.LogError("Failed To Restart Scanner Service: {}", ex.Message);
         }
         finally
         {
            _semaphore.Release();
         }
      }

      public void QueueScan(IMediaLibrary library)
      {
         foreach (var folder in AvailableRoots(library))
         {
            _taskQueue.Queue(Key(library, folder), cancellationToken =>
            {
               string uuid = System.Guid.NewGuid().ToString();

               return Task.Run(() => ScanAsync(uuid, library, folder, "Manual", _cancellationTokenSource.Token), _cancellationTokenSource.Token);
            });
         }

         _logger.LogInformation("Manual Scan Queued: {}", library.Core);
      }

      /// <summary>
      /// A folder as it's scanned on its own, which is to be one of the folders that are scanned
      /// or in one of them, whatever it's written like. It's of the very letters of
      /// those, small and capital, as the entries of the index are found by them.
      /// </summary>
      /// <param name="path">The path of the folder as it was asked for.</param>
      /// <param name="folders">The folders that are scanned.</param>
      /// <returns>The full path of the folder without a separator at its end, or nothing when it's none of them.</returns>
      internal static string? Folder(string? path, IEnumerable<string> folders)
      {
         return LibraryPaths.Resolve(path, folders);
      }

      /// <summary>
      /// The query of the entries of a folder and of all there is in it, which are the ones whose
      /// full path starts with that of the folder and a separator, as /Photos/2024-backup is not
      /// in /Photos/2024. The path is taken as it is, whatever characters it has.
      /// </summary>
      /// <param name="folder">The full path of the folder.</param>
      internal static string Under(string folder)
      {
         return "{!prefix f=fullPath}" + Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;
      }

      /// <summary>
      /// The folder to scan for one that was asked for: itself when it's there, or the nearest one
      /// above it that is and is still one to scan, as a folder that's gone is only cleared of
      /// the index by the scan of the one it was in.
      /// </summary>
      /// <param name="folder">The full path of the folder, as <see cref="Folder"/> gives it.</param>
      /// <param name="folders">The folders that are scanned.</param>
      /// <param name="exists">Whether a folder is there.</param>
      /// <returns>The full path of the folder to scan, or nothing when there's none.</returns>
      internal static string? Existing(string? folder, IEnumerable<string> folders, Func<string, bool> exists)
      {
         var roots = folders.ToList();

         while ((folder != null) && !exists(folder))
         {
            folder = Folder(Path.GetDirectoryName(folder), roots);
         }

         return folder;
      }

      public bool QueueScan(IMediaLibrary library, string path)
      {
         var folders = library.Folders.All;

         // Never the home of another user, whichever folder of the library the homes are in
         string? asked = library.Contains(path) ? Folder(path, folders) : null;
         string? folder = Existing(asked, folders, Directory.Exists);

         if ((asked == null) || (folder == null)) return false;

         // The one above a folder that's gone is scanned for it, which holds none of what was asked for alone
         string? gone = (folder == asked) ? null : asked;

         // By the folder, as the scans of all the folders are, so one of them isn't queued twice
         _taskQueue.Queue(Key(library, asked), cancellationToken =>
         {
            string uuid = System.Guid.NewGuid().ToString();

            return Task.Run(() => ScanAsync(uuid, library, folder, "Manual", _cancellationTokenSource.Token, gone), _cancellationTokenSource.Token);
         });

         _logger.LogInformation("Manual Scan Queued: {}", folder);

         return true;
      }

      public void QueueCleanup()
      {
         _taskQueue.Queue("Manual Cleanup", cancellationToken =>
         {
            string uuid = System.Guid.NewGuid().ToString();

            return Task.Run(() => CleanupAsync(uuid, _cancellationTokenSource.Token), _cancellationTokenSource.Token);
         });

         _logger.LogInformation("Manual Cleanup Queued.");
      }

      /// <summary>
      /// An entry of the index as a scan knows it, which is where it is and what it is alone.
      /// </summary>
      internal sealed record Entry(string Id, string Type, string FullPath, DateTime? DateAdded);

      /// <summary>
      /// What a scan removes of the index once it's gone through a folder.
      /// </summary>
      /// <param name="Duplicates">The entries of a path that has an older one, which are removed whatever the rest.</param>
      /// <param name="Files">The entries of the files that are gone and are to be removed.</param>
      /// <param name="Folders">The entries of the folders that are gone and are to be removed, the deepest first, as a folder is only removed once it's empty.</param>
      /// <param name="Held">How many entries are gone and yet left as they are, there being too many of them to be sure of.</param>
      internal sealed record Removals(IReadOnlyList<Entry> Duplicates, IReadOnlyList<Entry> Files, IReadOnlyList<Entry> Folders, int Held)
      {
         public static readonly Removals None = new([], [], [], 0);

         /// <summary>How many of the gone ones are to be removed.</summary>
         public int Count => Files.Count + Folders.Count;
      }

      /// <summary>
      /// How many entries are to be gone at once before it's doubted, when they're more than half
      /// of what's indexed of the folder.
      /// </summary>
      internal const int Doubted = 100;

      /// <summary>
      /// Tells what a scan is to remove of the index out of the entries of the folder it scans:
      /// the duplicates of a path but the oldest, and the files and the folders that are gone.
      /// The gone ones are held when the folder has no files at all, or when 100 or more of them
      /// that are more than half of its entries are gone, as that's how a share that fails to
      /// list its files looks. A scan that was asked for by hand holds none, but when it's of
      /// the folder above one that was asked for and is gone, it holds none of that one alone.
      /// </summary>
      /// <param name="entries">The entries of the folder and of all there is in it.</param>
      /// <param name="exists">Whether an entry is still there, which the disk is to be asked.</param>
      /// <param name="found">How many files the folder was found to have.</param>
      /// <param name="manual">Whether the scan was asked for by hand.</param>
      /// <param name="asked">The folder that was asked for when the one above it is scanned in its place, with a separator at its end.</param>
      internal static Removals Missing(IEnumerable<Entry> entries, Func<Entry, bool> exists, int found, bool manual, string? asked = null)
      {
         var duplicates = new List<Entry>();
         var files = new List<Entry>();
         var folders = new List<Entry>();
         var doubted = new List<Entry>();
         int total = 0;

         foreach (var group in entries.Where(entry => !string.IsNullOrEmpty(entry.Id) && !string.IsNullOrEmpty(entry.FullPath))
                                      .GroupBy(entry => entry.FullPath, StringComparer.Ordinal))
         {
            // The oldest of a path is the one that's kept
            var ordered = group.OrderBy(entry => entry.DateAdded ?? DateTime.MaxValue).ToList();
            var entry = ordered[0];

            duplicates.AddRange(ordered.Skip(1));

            bool folder = entry.Type == nameof(MediaContainerType.Folder);
            bool file = entry.Type is nameof(MediaContainerType.Photo) or nameof(MediaContainerType.Video);

            // Anything else, such as a drive or a server, isn't a scan's to remove
            if (!folder && !file) continue;

            // What was asked for by hand is removed whatever there is of it
            bool sure = manual && ((asked == null) || entry.FullPath.StartsWith(asked, StringComparison.Ordinal));

            if (!sure) total++;

            if (exists(entry)) continue;

            (sure ? (folder ? folders : files) : doubted).Add(entry);
         }

         bool held = (doubted.Count > 0) && ((found == 0) || ((doubted.Count >= Doubted) && (doubted.Count * 2 > total)));

         if (!held)
         {
            files.AddRange(doubted.Where(entry => entry.Type != nameof(MediaContainerType.Folder)));
            folders.AddRange(doubted.Where(entry => entry.Type == nameof(MediaContainerType.Folder)));
         }

         // A folder is longer than the one it's in, so the longest are the deepest
         return new Removals(duplicates, files, [.. folders.OrderByDescending(entry => entry.FullPath.Length)], held ? doubted.Count : 0);
      }

      /// <summary>
      /// Tells what a scan of a folder is to remove of the index, by asking the disk of each of
      /// its entries. Nothing is removed when the entries can't be read.
      /// </summary>
      /// <param name="path">The folder being scanned.</param>
      /// <param name="type">The type of the scan, of which the manual one holds nothing back.</param>
      /// <param name="files">The files the folder was found to have.</param>
      /// <param name="asked">The folder that was asked for when it's gone and the one above it is scanned in its place.</param>
      private Removals Missing(IMediaLibrary library, string path, string type, List<string> files, string? asked)
      {
         try
         {
            var solrIndexService = library.Index;

            // Only what tells where and what they are, as they can be a great many
            var entries = solrIndexService.Get(Under(path), ["id", "type", "fullPath", "dateAdded"])
                                          .Where(document => !string.IsNullOrEmpty(document.Id) && !string.IsNullOrEmpty(document.Type) && !string.IsNullOrEmpty(document.FullPath))
                                          .Select(document => new Entry(document.Id!, document.Type!, document.FullPath!, document.DateAdded))
                                          .ToList();

            // Nothing is known of what's in a mount that's away, which is not to say it's gone
            var away = (_services.GetService<IFileSystemService>()?.Mounts ?? [])
                       .Where(mount => !mount.Attached || !mount.Available)
                       .Select(mount => mount.Folder)
                       .ToList();

            var found = new HashSet<string>(files, StringComparer.Ordinal);

            bool Exists(Entry entry)
            {
               if (away.Any(folder => entry.FullPath.StartsWith(folder))) return true;

               if (entry.Type == nameof(MediaContainerType.Folder)) return Directory.Exists(entry.FullPath);

               // A file that was just found is there, and the disk is asked of any other
               return found.Contains(entry.FullPath) || File.Exists(entry.FullPath);
            }

            var removals = Missing(entries, Exists, files.Count, type == "Manual", (asked == null) ? null : Path.TrimEndingDirectorySeparator(asked) + Path.DirectorySeparatorChar);

            if (removals.Held > 0)
            {
               _logger.LogWarning("{} Of {} Media Library Entries Are Gone From: {}, Which Are Kept Until It's Scanned Manually.",
                                  removals.Held, entries.Count, path);
            }

            return removals;
         }
         catch (Exception e)
         {
            _logger.LogWarning("Failed To Enumerate The Media Library Entries Of: {}, Because: {}", path, e.Message);
            _logger.LogDebug("{}", e.ToString());

            return Removals.None;
         }
      }

      /// <summary>
      /// Removes what a scan is to remove of the index. Each of the gone ones is looked at once
      /// more as it's removed, so one that's back, in a mount that's away or being moved is kept.
      /// They're removed one after the other, the files before the folders: the last file of a
      /// folder that's gone takes the folder with it, and all there was in it, so the ones that
      /// come after are asked of the index first and left alone when they're no longer in it.
      /// </summary>
      /// <param name="removals">What's to be removed.</param>
      /// <param name="report">Tells the progress by the path of the entry being removed.</param>
      private async Task RemoveAsync(IMediaLibrary library, Removals removals, Func<string, Task> report, CancellationToken cancellationToken)
      {
         if ((removals.Duplicates.Count == 0) && (removals.Count == 0)) return;

         var solrIndexService = library.Index;

         foreach (var entry in removals.Duplicates)
         {
            cancellationToken.ThrowIfCancellationRequested();

            _logger.LogWarning("Duplicate Solr Entry Detected: {}: {}", "fullPath", entry.FullPath);

            if (solrIndexService.Delete(entry.Id))
            {
               _logger.LogInformation("Duplicate {} Removed: {}", entry.Type, entry.Id);
            }
         }

         if (removals.Count == 0) return;

         _logger.LogInformation("Removing {} Media Library Entries...", removals.Count);

         foreach (var entry in removals.Files.Concat(removals.Folders))
         {
            cancellationToken.ThrowIfCancellationRequested();

            // Inform the client(s) of the current progress
            await report(entry.FullPath);

            try
            {
               // One that's gone from the index is not to be looked for by its id, which would make a new one of it
               if (solrIndexService.Count("id", entry.Id) == 0) continue;

               // It's removed as it's saved, if it's still found to be gone
               using var mediaContainer = library.UpdateMediaContainer(id: entry.Id, type: entry.Type);
            }
            catch (Exception e)
            {
               _logger.LogWarning("Failed To Update: {}, Because: {}", entry.FullPath, e.Message);
               _logger.LogDebug("{}", e.ToString());
            }
         }
      }

      public async Task CleanupAsync(string uuid, CancellationToken cancellationToken)
      {
         Cleaning = true;

         var watch = new Stopwatch();

         _logger.LogInformation("Thumbnails Database Cleanup Started.");

         watch.Start();

         var thumbnailsDatabase = _services.GetRequiredService<IThumbnailsDatabase>();

         try
         {
            _logger.LogInformation("Retrieving All Media Containers From Solr...");

            // The thumbnails are shared by the libraries of all the users, so one is an orphan
            // only when none of them has it. Should any of them fail to tell what it has, the
            // exception ends the cleanup here, before anything is removed.
            var solrIds = new HashSet<string>(StringComparer.Ordinal);

            if (!_libraries.Complete)
            {
               throw new InvalidOperationException("The libraries of some of the users aren't open, and the thumbnails of their files can't be told from those of none.");
            }

            foreach (var library in _libraries.All)
            {
               cancellationToken.ThrowIfCancellationRequested();

               var documents = library.Index.Get("*:*", ["id", "thumbnailsId"]);

               if (documents.Count < documents.NumFound)
               {
                  throw new InvalidOperationException($"Only {documents.Count} of the {documents.NumFound} entries of {library.Core} were read.");
               }

               // The thumbnails of a file are stored by its key when it has one and by its id otherwise.
               solrIds.UnionWith(documents.Select(d => d.ThumbnailsId ?? d.Id).Where(id => !string.IsNullOrEmpty(id))!);
            }

            _logger.LogInformation("Found {} Media Containers in Solr.", solrIds.Count);

            _logger.LogInformation("Retrieving All Thumbnail IDs From Database...");

            // Get all IDs from the ThumbnailsDatabase
            var thumbnailIds = thumbnailsDatabase.GetIds();

            _logger.LogInformation("Found {} Thumbnail Entries in Database.", thumbnailIds.Count);

            // Find orphaned thumbnails (exist in database but not in Solr)
            var orphanedIds = thumbnailIds.Where(id => !solrIds.Contains(id)).ToList();

            int total = orphanedIds.Count;
            int index = -1;

            _logger.LogInformation("Found {} Orphaned Thumbnail Entries To Remove.", total);

            if (total == 0)
            {
               _logger.LogInformation("No Orphaned Thumbnails Found.");
            }
            else
            {
               // Use SemaphoreSlim to control concurrency
                  var semaphore = new SemaphoreSlim(_settings.CurrentValue.ParallelScannerTasks);
               var tasks = new List<Task>();

               foreach (var thumbnailId in orphanedIds)
               {
                  cancellationToken.ThrowIfCancellationRequested();

                  await semaphore.WaitAsync(cancellationToken);

                  var task = Task.Run(async () =>
                  {
                     try
                     {
                        int currentIndex = Interlocked.Increment(ref index);

                        // Inform the client(s) of the current progress
                        await _notificationService.ShowUpdateProgressAsync(uuid, "Cleaning Up Thumbnails Database", thumbnailId, currentIndex, total);

                        cancellationToken.ThrowIfCancellationRequested();

                        try
                        {
                           _logger.LogDebug("Deleting Orphaned Thumbnail {} / {}: {}", currentIndex + 1, total, thumbnailId);

                           // Delete the orphaned thumbnail entry
                           int deleted = thumbnailsDatabase.DeleteThumbnails(thumbnailId);

                           if (deleted > 0)
                           {
                              _logger.LogInformation("Orphaned Thumbnail Removed: {}", thumbnailId);
                           }
                        }
                        catch (Exception e)
                        {
                           _logger.LogWarning("Failed To Delete Thumbnail: {}, Because: {}", thumbnailId, e.Message);
                           _logger.LogDebug("{}", e.ToString());
                        }
                     }
                     finally
                     {
                        semaphore.Release();
                     }
                  }, CancellationToken.None);

                  tasks.Add(task);
               }

               // Wait for all tasks to complete
               await Task.WhenAll(tasks);
            }

            cancellationToken.ThrowIfCancellationRequested();

            _logger.LogInformation("Vacuuming Thumbnails Database...");

            thumbnailsDatabase.Vacuum();
         }
         catch (OperationCanceledException)
         {
            _logger.LogInformation("Cleanup Was Cancelled.");

            // Inform the client(s) of the cancellation
            await _notificationService.UpdateCancelledAsync(uuid, "Thumbnails Database Cleanup Cancelled");
         }
         catch (Exception e)
         {
            _logger.LogError("Thumbnails Database Cleanup Aborted With Nothing More Removed, Because: {}", e.Message);
            _logger.LogDebug("{}", e.ToString());
         }

         watch.Stop();

         // Inform the client(s) of the need to refresh
         await _notificationService.RefreshAllAsync("/");

         Cleaning = false;
         var ts = watch.Elapsed;
         _logger.LogInformation("Thumbnails Database Cleanup {} After {} Days, {} Hours, {} Minutes, {} Seconds.",
                                cancellationToken.IsCancellationRequested ? "Cancelled" : "Finished",
                                ts.Days, ts.Hours, ts.Minutes, ts.Seconds);
      }

      /// <summary>
      /// Queues what's to be done about a path that has changed for every library it's in, as a
      /// folder may be of several users.
      /// </summary>
      internal static bool IsUploadStagingPath(string path) => UploadStaging.Contains(path);

      private void QueueChange(string path, Action<IMediaLibrary, string> change)
      {
         if (IsUploadStagingPath(path)) return;
         foreach (var library in _libraries.All.Where(library => library.Contains(path)))
         {
            _taskQueue.Queue(Key(library, path), cancellationToken =>
            {
               var linkedCancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(_cancellationTokenSource.Token, cancellationToken);
               return Task.Run(() => { if (Open(library)) change(library, path); }, linkedCancellationTokenSource.Token);
            });
         }
      }

      private static void AddFile(IMediaLibrary library, string file)
      {
         using MediaFile? _ = library.InsertMediaFile(file);
      }

      private static void UpdateFile(IMediaLibrary library, string file)
      {
         using MediaContainer? _ = library.UpdateMediaContainer(path: file);
      }

      private void OnError(object source, ErrorEventArgs e)
      {
         // Specify what is done when an error has occurred.
         Debug.WriteLine($"Error: {e}");
      }

      private void OnCreated(object source, FileSystemEventArgs e)
      {
         // Specify what is done when a file is created.
         Debug.WriteLine($"File {e.ChangeType}: {e.FullPath}");

         // Queue the add operation.
         QueueChange(e.FullPath, AddFile);
      }

      private void OnChanged(object source, FileSystemEventArgs e)
      {
         // Specify what is done when a file is created, or deleted.
         Debug.WriteLine($"File {e.ChangeType}: {e.FullPath}");

         // Queue the add operation.
         QueueChange(e.FullPath, UpdateFile);
      }

      private void OnRenamed(object source, RenamedEventArgs e)
      {
         // Specify what is done when a file is renamed.
         Debug.WriteLine($"File Renamed: {e.OldFullPath} -> {e.FullPath}");

         // Queue the delete operation.
         QueueChange(e.OldFullPath, UpdateFile);

         // Queue the add operation.
         QueueChange(e.FullPath, AddFile);
      }
   }
}
