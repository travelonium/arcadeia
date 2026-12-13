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

using System.Security.Claims;
using Arcadeia.Configuration;
using Arcadeia.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Arcadeia.Security
{
   /// <summary>
   /// The one requirement behind every policy. With the authentication disabled the instance is
   /// public and everyone passes, what they may change being left to the read-only settings.
   /// </summary>
   public class AccessRequirement(bool admin) : IAuthorizationRequirement
   {
      public bool Admin { get; } = admin;
   }

   public class AccessHandler(IOptions<Settings> settings) : AuthorizationHandler<AccessRequirement>
   {
      // Read once at startup: whether the instance is public never changes while it runs
      private readonly bool _enabled = settings.Value.Security.Authentication.Enabled;

      protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, AccessRequirement requirement)
      {
         if (!_enabled)
         {
            context.Succeed(requirement);
         }
         else if (!requirement.Admin && context.Resource is HttpContext { } http && http.GetEndpoint() is null)
         {
            // Nothing of the application answers this: what's left to is the interface itself,
            // which is the same for everyone and is where one signs in. Whatever it then asks
            // for is an endpoint, and is refused to one who hasn't.
            context.Succeed(requirement);
         }
         else if (context.User.Identity?.IsAuthenticated == true && (!requirement.Admin || context.User.IsInRole(UserRoles.Admin)))
         {
            context.Succeed(requirement);
         }

         return Task.CompletedTask;
      }
   }

   public static class Access
   {
      /// <summary>The name of the policy only admins pass.</summary>
      public const string Admin = "Admin";

      /// <summary>The claim carrying the stamp of the user as of when they signed in.</summary>
      public const string Stamp = "arcadeia:stamp";

      public static string? Id(this ClaimsPrincipal principal) => principal.FindFirstValue(ClaimTypes.NameIdentifier);

      /// <summary>
      /// Whether the caller may see and change what's sensitive: an admin, or anyone at all on a
      /// public instance the settings of which aren't read-only.
      /// </summary>
      public static bool IsPrivileged(this ClaimsPrincipal principal, Settings settings)
      {
         return settings.Security.Authentication.Enabled ? principal.IsInRole(UserRoles.Admin) : !settings.Security.Settings.ReadOnly;
      }

      public static ClaimsPrincipal Principal(User user, string scheme)
      {
         var identity = new ClaimsIdentity(
         [
            new Claim(ClaimTypes.NameIdentifier, user.Id),
            new Claim(ClaimTypes.Name, user.Username),
            new Claim(ClaimTypes.Role, user.Role),
            new Claim(Stamp, user.Stamp),
         ], scheme);

         return new ClaimsPrincipal(identity);
      }
   }
}
