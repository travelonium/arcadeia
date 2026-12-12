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

using System.Collections.Concurrent;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Arcadeia.Hubs
{
   /// <summary>
   /// The connections of every user, for them to be closed when the sessions of a user end.
   /// </summary>
   public class HubConnections
   {
      private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, HubCallerContext>> _connections = new();

      public void Add(HubCallerContext context)
      {
         if (context.UserIdentifier is not string user) return;

         _connections.GetOrAdd(user, _ => new())[context.ConnectionId] = context;
      }

      public void Remove(HubCallerContext context)
      {
         if (context.UserIdentifier is not string user) return;

         if (_connections.TryGetValue(user, out var connections)) connections.TryRemove(context.ConnectionId, out _);
      }

      /// <summary>Closes all the connections of a user.</summary>
      public void Drop(string user)
      {
         if (!_connections.TryRemove(user, out var connections)) return;

         foreach (var context in connections.Values) context.Abort();
      }
   }

   [Authorize]
   public class SignalRHub(HubConnections connections) : Hub
   {
      /// <summary>The group of the connections of the admins.</summary>
      public const string Admins = "Admins";

      public override async Task OnConnectedAsync()
      {
         connections.Add(Context);

         if (Context.User?.IsInRole(Users.UserRoles.Admin) == true)
         {
            await Groups.AddToGroupAsync(Context.ConnectionId, Admins);
         }

         await base.OnConnectedAsync();
      }

      public override Task OnDisconnectedAsync(Exception? exception)
      {
         connections.Remove(Context);

         return base.OnDisconnectedAsync(exception);
      }
   }
}
