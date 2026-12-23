using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Its.Onix.Api.Models;
using Its.Onix.Api.ModelsViews;
using Its.Onix.Api.Services;
using Its.Onix.Api.ViewsModels;

namespace Prom.LPR.Api.Controllers
{
    [ApiController]
    [Authorize(Policy = "GenericRolePolicy")]
    [Route("/api/[controller]")]
    public class PointController : ControllerBase
    {
        private readonly IPointService svc;
        private readonly IOrganizationService _organizationSvc;

        [ExcludeFromCodeCoverage]
        public PointController(IPointService service, IOrganizationService organizationSvc)
        {
            svc = service;
            _organizationSvc = organizationSvc;
        }

        // Self-service equivalent of AdminWalletController.GetPointWalletByOrgId, scoped to the
        // caller's own org via {id} — tenant users have no "global" claim so the admin-api route 401s.
        [ExcludeFromCodeCoverage]
        [HttpGet]
        [Route("org/{id}/action/GetPointWalletByOrgId")]
        public async Task<IActionResult> GetPointWalletByOrgId(string id)
        {
            var org = await _organizationSvc.GetOrganization(id);
            if (org?.OrgId == null)
            {
                return Ok(new MVWallet { Status = "ORG_NOTFOUND", Description = $"Organization not found for [{id}]" });
            }

            var refId = org.OrgId.ToString()!;
            var result = await svc.GetOrCreatePointWalletByRefId(id, refId, "TenantPoint", $"THB:PointWallet:{id}", $"Auto generated wallet for THB point for [{org.OrgName ?? id}]");

            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/{id}/action/AddPoint/{walletId}")]
        public async Task<IActionResult> AddPoint(string id, string walletId, [FromBody] MPointTx request)
        {
            request.WalletId = walletId;
            var result = await svc.AddPoint(id, request);

            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/{id}/action/DeductPoint/{walletId}")]
        public async Task<IActionResult> DeductPoint(string id, string walletId, [FromBody] MPointTx request)
        {
            request.WalletId = walletId;
            var result = await svc.DeductPoint(id, request);

            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/{id}/action/GetPointTxsByWalletId/{walletId}")]
        public async Task<IActionResult> GetPointTxsByWalletId(string id, string walletId, [FromBody] VMPointTx request)
        {
            if (request.Limit <= 0)
            {
                request.Limit = 100;
            }

            request.WalletId = walletId;
            var result = await svc.GetPointTxsByWalletId(id, request);

            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/{id}/action/GetPointTxsCountByWalletId/{walletId}")]
        public async Task<IActionResult> GetPointTxsCountByWalletId(string id, string walletId, [FromBody] VMPointTx request)
        {
            request.WalletId = walletId;
            var result = await svc.GetPointTxsCountByWalletId(id, request);

            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/{id}/action/GetPointBalanceByWalletId/{walletId}")]
        public async Task<IActionResult> GetPointBalanceByWalletId(string id, string walletId, [FromBody] VMPointBalance request)
        {
            request.WalletId = walletId;
            var result = await svc.GetPointBalanceByWalletId(id, request);

            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/{id}/action/AddWallet")]
        public async Task<IActionResult> AddWallet(string id, [FromBody] MWallet request)
        {
            var result = await svc.AddWallet(id, request);
            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/{id}/action/GetWallets")]
        public async Task<IActionResult> GetWallets(string id, [FromBody] VMWallet request)
        {
            var result = await svc.GetWallets(id, request);
            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/{id}/action/GetWalletsCount")]
        public async Task<IActionResult> GetWalletsCount(string id, [FromBody] VMWallet request)
        {
            var result = await svc.GetWalletsCount(id, request);
            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpGet]
        [Route("org/{id}/action/GetWalletById/{walletId}")]
        public async Task<IActionResult> GetWalletById(string id, string walletId)
        {
            var result = await svc.GetWalletById(id, walletId);
            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpGet]
        [Route("org/{id}/action/GetWalletByCustomerId/{customerId}")]
        public async Task<IActionResult> GetWalletByCustomerId(string id, string customerId)
        {
            var result = await svc.GetWalletByCustomerId(id, customerId);
            return Ok(result);
        }

        // ข้อ 5a (x014) : หน้า customer ใช้ดึงยอดหนี้ (wallet type=AccountReceivable) ของลูกค้าแต่ละคน
        [ExcludeFromCodeCoverage]
        [HttpGet]
        [Route("org/{id}/action/GetWalletByRefIdAndType/{refId}/{walletType}")]
        public async Task<IActionResult> GetWalletByRefIdAndType(string id, string refId, string walletType)
        {
            var result = await svc.GetWalletByRefIdAndType(id, refId, walletType);
            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/{id}/action/UpdateWalletById/{walletId}")]
        public async Task<IActionResult> UpdateWalletById(string id, string walletId, [FromBody] MWallet request)
        {
            var result = await svc.UpdateWalletById(id, walletId, request);
            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/{id}/action/AttachCustomerToWalletById/{walletId}/{customerId}")]
        public async Task<IActionResult> AttachCustomerToWalletById(string id, string walletId, string customerId)
        {
            var result = await svc.AttachCustomerToWalletById(id, walletId, customerId);
            return Ok(result);
        }
        
        [ExcludeFromCodeCoverage]
        [HttpDelete]
        [Route("org/{id}/action/DeleteWalletById/{walletId}")]
        public async Task<IActionResult> DeleteWalletById(string id, string walletId)
        {
            var result = await svc.DeleteWalletById(id, walletId);
            return Ok(result);
        }

        // ─── V2 : Inventory (ใช้โดยหน้าจอ Item Transaction ของ Please ERP) ──────────────

        [ExcludeFromCodeCoverage]
        [HttpGet]
        [Route("org/{id}/action/GetWalletsByLocationId/{locationId}")]
        public async Task<IActionResult> GetWalletsByLocationId(string id, string locationId)
        {
            var result = await svc.GetWalletsByLocationId(id, locationId);
            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpGet]
        [Route("org/{id}/action/GetWalletsByItemId/{itemId}")]
        public async Task<IActionResult> GetWalletsByItemId(string id, string itemId)
        {
            var result = await svc.GetWalletsByItemId(id, itemId);
            return Ok(result);
        }

        // ข้อ 5a (x014) : หน้า customer list ใช้ดึงยอดหนี้รวมของลูกค้าทุกคน (group by RefId) ในครั้งเดียว
        [ExcludeFromCodeCoverage]
        [HttpGet]
        [Route("org/{id}/action/GetWalletBalancesGroupByRefId/{walletType}")]
        public async Task<IActionResult> GetWalletBalancesGroupByRefId(string id, string walletType)
        {
            var result = await svc.GetWalletBalancesGroupByRefId(id, walletType);
            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/{id}/action/GetPointTxsByLocationItemId/{locationId}/{itemId}")]
        public async Task<IActionResult> GetPointTxsByLocationItemId(string id, string locationId, string itemId, [FromBody] VMPointTx request)
        {
            if (request.Limit <= 0)
            {
                request.Limit = 100;
            }

            var result = await svc.GetPointTxsByLocationItemId(id, locationId, itemId, request);
            return Ok(result);
        }
    }
}
