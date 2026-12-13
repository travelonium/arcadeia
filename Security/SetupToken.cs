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

using System.Security.Cryptography;
using System.Text;
using Arcadeia.Configuration;
using Arcadeia.Users;
using Microsoft.Extensions.Options;

namespace Arcadeia.Security
{
   /// <summary>Proof that whoever creates the first admin can reach the instance, not only its web port.</summary>
   public interface ISetupToken
   {
      /// <summary>Whether a token was made and is still to be used, so the setup asks for one.</summary>
      bool Required { get; }

      /// <summary>Whether the given token is the one that was made, compared in constant time.</summary>
      bool Matches(string? token);

      /// <summary>Forgets the token and removes its file, once the setup is done.</summary>
      void Consume();
   }

   /// <summary>
   /// The first admin is created without anyone signed in, so its only other gate is that there are
   /// no users yet. An empty user store happens not only on a fresh install but also when the data
   /// directory is lost or moved while a library and its index remain, and then anyone who reaches
   /// the web port could take the instance over. A one-time token, made at a start with no users and
   /// put where only someone with access to the host can read it (the log, which only an admin is
   /// served, and a file next to the user store that a raised log level can't hide), is asked for as
   /// that proof. It's made only at a start, never while the instance runs, so a stream left open to
   /// a just-removed admin can't receive it.
   /// </summary>
   public class SetupToken(IUserStore users, IOptions<Settings> settings, ILogger<SetupToken> logger) : ISetupToken, IHostedService
   {
      private const string FileName = "setup.token";

      private readonly object _lock = new();
      private byte[]? _token;
      private string? _file;

      public bool Required
      {
         get { lock (_lock) return _token is not null; }
      }

      public Task StartAsync(CancellationToken cancellationToken)
      {
         if (settings.Value.Security.Authentication.Enabled && !users.Any) Generate();

         return Task.CompletedTask;
      }

      public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

      public bool Matches(string? token)
      {
         if (string.IsNullOrEmpty(token)) return false;

         lock (_lock)
         {
            return _token is not null && CryptographicOperations.FixedTimeEquals(_token, Encoding.UTF8.GetBytes(token));
         }
      }

      public void Consume()
      {
         lock (_lock) _token = null;

         try
         {
            if (_file is not null && File.Exists(_file)) File.Delete(_file);
         }
         catch (Exception e) when (e is IOException or UnauthorizedAccessException)
         {
            logger.LogWarning("Failed To Remove The Setup Token File: {}, Because: {}", _file, e.Message);
         }
      }

      /// <summary>Makes the token, stores it, and puts it where the operator can read it.</summary>
      private void Generate()
      {
         // URL and copy safe, 256 bits of randomness.
         var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

         lock (_lock) _token = Encoding.UTF8.GetBytes(token);

         var wrote = TryWriteFile(token);

         // The log is served to admins alone, and there are none yet, so the token is safe in it; the
         // file is the fallback for when a raised log level would hide this line.
         if (wrote)
         {
            logger.LogWarning("First-Admin Setup Is Open. The Setup Token Is In {} And Here: {}", _file, token);
         }
         else
         {
            logger.LogWarning("First-Admin Setup Is Open. The Setup Token (Its File Couldn't Be Written) Is: {}", token);
         }
      }

      /// <summary>Writes the token to a file next to the user store that only its owner can read.</summary>
      private bool TryWriteFile(string token)
      {
         try
         {
            var directory = Path.GetFullPath(settings.Value.Thumbnails.Database.Path);

            Directory.CreateDirectory(directory);

            _file = Path.Combine(directory, FileName);

            File.WriteAllText(_file, token + Environment.NewLine);

            if (!OperatingSystem.IsWindows())
            {
#pragma warning disable CA1416
               File.SetUnixFileMode(_file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
#pragma warning restore CA1416
            }

            return true;
         }
         catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
         {
            _file = null;

            return false;
         }
      }
   }
}
