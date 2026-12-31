using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Its.Onix.Api.Services;
using Its.Onix.Api.ViewsModels;

namespace Its.Onix.Api.Controllers
{
    [ApiController]
    [Authorize(Policy = "GenericRolePolicy")]
    [Route("/admin-api/[controller]")]
    public class AdminOrgUsersController : ControllerBase
    {
        private readonly IAdminOrgUserService svc;

        [ExcludeFromCodeCoverage]
        public AdminOrgUsersController(IAdminOrgUserService service)
        {
            svc = service;
        }

        [HttpPost]
        [Route("org/global/action/GetUsers")]
        public async Task<IActionResult> GetUsers([FromBody] VMUser param)
        {
            if (param.Limit <= 0)
            {
                param.Limit = 100;
            }

            var result = await svc.GetUsers(param);
            return Ok(result);
        }

        [HttpPost]
        [Route("org/global/action/GetUserCount")]
        public async Task<IActionResult> GetUserCount([FromBody] VMUser param)
        {
            var result = await svc.GetUserCount(param);
            return Ok(result);
        }

        [HttpGet]
        [Route("org/global/action/GetUserOrganizations/{userName}")]
        public async Task<IActionResult> GetUserOrganizations(string userName)
        {
            var result = await svc.GetUserOrganizations(userName);
            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpDelete]
        [Route("org/global/action/DeleteUserEverywhere/{userName}")]
        public async Task<IActionResult> DeleteUserEverywhere(string userName)
        {
            var result = await svc.DeleteUserEverywhere(userName);

            Response.Headers.Append("CUST_STATUS", result.Status);
            return Ok(result);
        }
    }
}
