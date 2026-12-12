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
using Arcadeia.Solr;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Arcadeia.Controllers
{
   /// <summary>
   /// The one way to Solr from outside: the searches of the UI, which go to the core of the
   /// caller and nowhere else. Solr itself isn't reachable from outside any longer.
   /// </summary>
   [ApiController]
   [Route("api/[controller]")]
   public class SolrController(IHttpClientFactory factory, IMediaLibrary mediaLibrary, ILogger<SolrController> logger) : Controller
   {
      /// <summary>The address the UI is told to search at, in place of the Solr.URL setting.</summary>
      public const string Path = "/api/solr";

      private const int Megabyte = 1024 * 1024;

      /// <summary>The URL of the core the searches of the caller go to.</summary>
      private string Core => mediaLibrary.Index.URL;

      // GET: /api/solr/select
      [HttpGet("select")]
      public Task Get(CancellationToken cancellationToken)
      {
         return Select(Request.Query.SelectMany(x => x.Value.Select(value => new KeyValuePair<string, string>(x.Key, value ?? ""))), cancellationToken);
      }

      // POST: /api/solr/select
      /// <summary>A search in the body of the request, for when there's too much of it for an address.</summary>
      [HttpPost("select")]
      [Consumes("application/x-www-form-urlencoded")]
      [RequestSizeLimit(64 * Megabyte)]
      [RequestFormLimits(ValueLengthLimit = 32 * Megabyte, ValueCountLimit = 4096, KeyLengthLimit = 256)]
      public async Task Post(CancellationToken cancellationToken)
      {
         var form = await Request.ReadFormAsync(cancellationToken);

         await Select(form.SelectMany(x => x.Value.Select(value => new KeyValuePair<string, string>(x.Key, value ?? ""))), cancellationToken);
      }

      private async Task Select(IEnumerable<KeyValuePair<string, string>> input, CancellationToken cancellationToken)
      {
         var parameters = SolrSelect.Build(input, out var error);

         if (parameters is null)
         {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            await Response.WriteAsJsonAsync(new { error = new { msg = error, code = 400 } }, cancellationToken);

            return;
         }

         try
         {
            var client = factory.CreateClient();

            // Always sent in the body, where there's room for however much there is
            using var request = new HttpRequestMessage(HttpMethod.Post, Core + "/select")
            {
               Content = new FormUrlEncodedContent(parameters),
            };

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            Response.StatusCode = (int)response.StatusCode;
            Response.ContentType = response.Content.Headers.ContentType?.ToString() ?? "application/json";
            Response.Headers.CacheControl = "no-store";

            await response.Content.CopyToAsync(Response.Body, cancellationToken);
         }
         catch (OperationCanceledException)
         {
            // The client has gone or asked for something else
         }
         catch (Exception e)
         {
            logger.LogError("Solr Search Failed, Because: {Message}", e.Message);

            if (!Response.HasStarted)
            {
               Response.StatusCode = StatusCodes.Status502BadGateway;
               await Response.WriteAsJsonAsync(new { error = new { msg = "The index can't be reached.", code = 502 } }, cancellationToken);
            }
         }
      }
   }
}
