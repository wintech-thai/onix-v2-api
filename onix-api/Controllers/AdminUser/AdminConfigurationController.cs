using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Its.Onix.Api.Services;
using Its.Onix.Api.Models;
using Its.Onix.Api.ViewsModels;
using Its.Onix.Api.Utils;

namespace Its.Onix.Api.Controllers
{
    [Authorize(Policy = "GenericRolePolicy")]
    [ApiController]
    [Route("/admin-api/[controller]")]
    public class AdminConfigurationController : ControllerBase
    {
        private readonly IConfigurationService svc;
        private readonly IJobService _jobService;

        [ExcludeFromCodeCoverage]
        public AdminConfigurationController(IConfigurationService service, IJobService jobService)
        {
            svc = service;
            _jobService = jobService;
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/global/action/EnableConfigById/{configId}")]
        public async Task<IActionResult> EnableConfigById(string configId)
        {
            var result = await svc.SetConfigStatusById("global", configId, "Active");
            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/global/action/DisableConfigById/{configId}")]
        public async Task<IActionResult> DisableConfigById(string configId)
        {
            var result = await svc.SetConfigStatusById("global", configId, "Disabled");
            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpGet]
        [AllowAnonymous] //ยอมให้ทุกคนเข้าถึงได้ เพราะต้องใช้ในการแสดงผลหน้าแรก
        [Route("org/global/action/GetBrandConfig")]
        public async Task<IActionResult> GetBrandConfig()
        {
            var result = await svc.GetBrandConfig("global", true);
            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [Obsolete("Brand logo is now uploaded as base64 directly via SetBrandConfig. Kept only until legacy clients stop calling it.")]
        [HttpPost]
        [Route("org/global/action/GetBrandLogoUploadPresignedUrl")]
        public async Task<IActionResult> GetBrandLogoUploadPresignedUrl([FromBody] VMUploadDocument request)
        {
#pragma warning disable CS0618 // Obsolete — kept for legacy clients only
            var result = await svc.GetBrandLogoUploadPresignedUrl("global", request);
#pragma warning restore CS0618
            Response.Headers.Append("CUST_STATUS", result!.Status);

            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpGet]
        [AllowAnonymous] //ยอมให้ web frontend ดึงรูปมาแสดงตรง ๆ ได้เหมือน image URL ทั่วไป
        [Route("org/global/action/GetBrandLogoImage")]
        public async Task<IActionResult> GetBrandLogoImage()
        {
            var (bytes, mimeType) = await svc.GetBrandLogoImageBytes("global");
            if (bytes == null)
            {
                return NotFound();
            }

            // URL นี้เป็น static path เดิมตลอด (ไม่มี signature/query แบบ presigned URL เก่า)
            // ต้องกัน browser/CDN cache ไว้ ไม่งั้นอัปโหลดโลโก้ใหม่แล้วจะยังเห็นรูปเก่าหรือ 404 ค้าง
            Response.Headers.CacheControl = "no-store";

            return File(bytes, string.IsNullOrEmpty(mimeType) ? "image/png" : mimeType);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/global/action/SetBrandConfig")]
        public async Task<IActionResult> SetBrandConfig([FromBody] MConfiguration cfg)
        {
            var result = await svc.SetBrandConfig("global", cfg);
            return Ok(result);
        }

        // scope: "Backend" (the Admin/Merchant Next.js apps) or "Api" (onix-api itself) —
        // each side can be configured/tested independently.
        [ExcludeFromCodeCoverage]
        [HttpGet]
        [AllowAnonymous] //คนที่จะมาเรียก API นี้คือ backend เอง เพื่อดูว่าจะอ่าน client ip จากไหน
        [Route("org/global/action/GetClientIpSource/{scope}")]
        public async Task<IActionResult> GetClientIpSource(string scope)
        {
            var result = await svc.GetClientIpSource("global", scope);
            var (resolved, rawHeaderValue) = ServiceUtils.ResolveClientIpDetailed(Request, result?.Configuration?.ClientIpSourceConfig);
            result!.ResolvedIp = string.IsNullOrEmpty(resolved) ? null : resolved;
            result.RawHeaderValue = rawHeaderValue;

            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/global/action/SetClientIpSource/{scope}")]
        public async Task<IActionResult> SetClientIpSource(string scope, [FromBody] MConfiguration cfg)
        {
            var result = await svc.SetClientIpSource("global", scope, cfg);
            return Ok(result);
        }

        //x091 : ต้อง authen ถึงจะอ่านค่า SMTP config ได้ (ไม่มี [AllowAnonymous] เหมือน GetBrandConfig)
        [ExcludeFromCodeCoverage]
        [HttpGet]
        [Route("org/global/action/GetSmtpConfig")]
        public async Task<IActionResult> GetSmtpConfig()
        {
            var result = await svc.GetSmtpConfig("global");
            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/global/action/SetSmtpConfig")]
        public async Task<IActionResult> SetSmtpConfig([FromBody] MConfiguration cfg)
        {
            var result = await svc.SetSmtpConfig("global", cfg);
            return Ok(result);
        }

        //x093 4 : ต้อง authen ถึงจะอ่านค่า Payment Confirmation key ได้ (เหมือน SMTP config)
        [ExcludeFromCodeCoverage]
        [HttpGet]
        [Route("org/global/action/GetPaymentConfirmationConfig")]
        public async Task<IActionResult> GetPaymentConfirmationConfig()
        {
            var result = await svc.GetPaymentConfirmationConfig("global");
            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/global/action/SetPaymentConfirmationConfig")]
        public async Task<IActionResult> SetPaymentConfirmationConfig([FromBody] MConfiguration cfg)
        {
            var result = await svc.SetPaymentConfirmationConfig("global", cfg);
            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/global/action/SubmitTestEmailJob")]
        public IActionResult SubmitTestEmailJob([FromBody] VMSubmitTestEmail request)
        {
            if (string.IsNullOrEmpty(request.ToEmail))
            {
                return Ok(new { Status = "ERROR_EMAIL_REQUIRED", Description = "Test email recipient is required" });
            }

            // Each product (Please Payment, Please Access, ...) runs its own onix-api deployment with its
            // own Redis email-job stream/worker; this app-identifying header is already sent on every
            // proxied request by every admin console, so reuse it to route the job to the right stream.
            var appType = Request.Headers["Onix-Application-Type"].ToString();
            var emailJobType = appType == "PLEASE-ACCESS" ? "PleaseAccessEmailSend" : "PleasePaymentEmailSend";

            var job = new MJob
            {
                Name = $"{Guid.NewGuid()}",
                Description = "AdminConfigurationController.SubmitTestEmailJob()",
                Type = emailJobType,
                Status = "Pending",
                Tags = "smtp-test-email",
                Parameters =
                [
                    new NameValue { Name = "TEST_EMAIL_ADDRESS", Value = request.ToEmail },
                ]
            };

            var result = _jobService.AddJob("global", job);
            return Ok(new { Status = "OK", Description = "Success", JobId = result?.Job?.Id });
        }

        [ExcludeFromCodeCoverage]
        [HttpGet]
        [Route("org/global/action/GetTestEmailJobById/{jobId}")]
        public IActionResult GetTestEmailJobById(string jobId)
        {
            var result = _jobService.GetJobById("global", jobId);
            return Ok(result);
        }
    }
}
