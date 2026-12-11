using System.Diagnostics.CodeAnalysis;
using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Its.Onix.Api.Services;

namespace Its.Onix.Api.Controllers
{
    // public-api/* so BlacklistMiddleware skips OrgId resolution — guest browser hits this via redirect+OTP, no API key/session to auth with.
    [AllowAnonymous]
    [ApiController]
    [Route("/public-api/[controller]")]
    public class PortalPageRedirectController : ControllerBase
    {
        private readonly IPortalSessionService svc;

        [ExcludeFromCodeCoverage]
        public PortalPageRedirectController(IPortalSessionService portalSessionService)
        {
            svc = portalSessionService;
        }

        [ExcludeFromCodeCoverage]
        [HttpGet]
        [Route("action/Render")]
        public async Task<IActionResult> Render([FromQuery] string otp)
        {
            var (html, error) = await svc.RenderInternalPage(otp);

            Response.Headers.CacheControl = "no-store";

            if (html == null)
            {
                return Content(BuildErrorHtml(error ?? "This link is invalid or has expired"), "text/html");
            }

            return Content(html, "text/html");
        }

        private static string BuildErrorHtml(string message) =>
            $"<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Sign-in</title></head><body><p>{WebUtility.HtmlEncode(message)}</p></body></html>";
    }
}
