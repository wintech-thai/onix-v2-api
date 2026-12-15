using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Serilog;

namespace Its.Onix.Api.Controllers
{
    // PoC stub for FreeRadius (please-access-radius repo) to call via the rlm_rest
    // module. Deliberately public/unauthenticated for now — FreeRadius itself
    // enforces mTLS on its own RadSec listener before anything reaches this far.
    //
    // Current scope (x011-freeradius PoC): just dump whatever was POSTed and
    // return 200, so we can confirm the FreeRadius -> onix API leg works at all.
    // Fast-follow (not this round): parse "<portal-session-id>:<actual-username>"
    // out of the posted username and check it against MPortalSession via
    // IPortalSessionService/PortalSessionRepository (PortalSessionId, UserName,
    // Status fields already exist for exactly this check).
    [AllowAnonymous]
    [ApiController]
    [Route("/public-api/[controller]")]
    public class RadiusController : ControllerBase
    {
        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("action/Authenticate")]
        public async Task<IActionResult> Authenticate()
        {
            Request.EnableBuffering();
            using var reader = new StreamReader(Request.Body, leaveOpen: true);
            var rawBody = await reader.ReadToEndAsync();
            Request.Body.Position = 0;

            Log.Information("[Radius] Authenticate stub received ContentType={ContentType} Body={Body}", Request.ContentType, rawBody);

            // Keyed "reply:Reply-Message" so FreeRadius's rlm_rest module (JSON
            // response decoder) writes this straight into the reply attribute
            // list, surfacing it in the final Access-Accept — lets a tester see
            // what onix API actually received without needing cluster log access.
            var payload = new Dictionary<string, object>
            {
                ["reply:Reply-Message"] = $"onix received: {rawBody}",
            };
            return new JsonResult(payload);
        }
    }
}
