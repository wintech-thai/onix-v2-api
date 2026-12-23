using System.Text.Json;
using Its.Onix.Api.Database.Repositories;
using Its.Onix.Api.Models;
using Its.Onix.Api.ModelsViews;

namespace Its.Onix.Api.Services
{
    // ข้อ 3c : กดเติม point => สร้าง AccountDoc "PurchaseCash" + ขอ QR จาก payment gateway, แล้วอัปเดตสถานะตามผล
    public class PointTopUpService : IPointTopUpService
    {
        private readonly IAccountDocService _accountDocService;
        private readonly IPaymentGatewayService _paymentGatewayService;
        private readonly IPaymentGatewayRepository _paymentGatewayRepository;
        private readonly IMerchantService _merchantService;
        private readonly IOrganizationService _organizationService;

        public PointTopUpService(
            IAccountDocService accountDocService,
            IPaymentGatewayService paymentGatewayService,
            IPaymentGatewayRepository paymentGatewayRepository,
            IMerchantService merchantService,
            IOrganizationService organizationService)
        {
            _accountDocService = accountDocService;
            _paymentGatewayService = paymentGatewayService;
            _paymentGatewayRepository = paymentGatewayRepository;
            _merchantService = merchantService;
            _organizationService = organizationService;
        }

        public async Task<MVAccountDoc> CreatePointTopUp(string orgId, decimal amount)
        {
            if (amount <= 0)
            {
                return new MVAccountDoc { Status = "INVALID_AMOUNT", Description = "Amount must be greater than 0" };
            }

            // GetMerchants (list) ใช้ projection ที่ไม่ครบทุกฟิลด์ (ไม่มี PaymentGatewayId) จึงต้องดึงทีละตัวผ่าน GetMerchantByCode แทน
            var merchantResult = await _merchantService.GetMerchantByCode(orgId, orgId);
            var merchant = merchantResult.Merchant;

            string? payerEmail;
            Guid? paymentGatewayId;
            string notConfiguredLabel;

            if (merchant != null)
            {
                payerEmail = merchant.ContactEmail;
                paymentGatewayId = merchant.PaymentGatewayId;
                notConfiguredLabel = $"merchant [{merchant.Code}]";
            }
            else
            {
                // ไม่มี Merchant ใช้ Organization แทน
                var org = await _organizationService.GetOrganization(orgId);
                if (org?.OrgId == null)
                {
                    return new MVAccountDoc { Status = "MERCHANT_NOTFOUND", Description = $"Merchant/Organization not found for organization [{orgId}]" };
                }

                payerEmail = org.Email;
                paymentGatewayId = org.PaymentGatewayId;
                notConfiguredLabel = $"organization [{org.OrgCustomId}]";
            }

            if (paymentGatewayId == null)
            {
                return new MVAccountDoc { Status = "PAYMENT_GATEWAY_NOTCONFIGURED", Description = $"Point top-up payment gateway for {notConfiguredLabel} is not configured" };
            }

            _paymentGatewayRepository.SetCustomOrgId("global");
            var gateway = await _paymentGatewayRepository.GetPaymentGatewayById(paymentGatewayId.ToString()!);
            if (gateway?.Id == null)
            {
                return new MVAccountDoc { Status = "PAYMENT_GATEWAY_NOTCONFIGURED", Description = $"Point top-up payment gateway for {notConfiguredLabel} is not configured" };
            }

            var amountDouble = (double)amount;
            var doc = new MAccountDoc
            {
                DocumentType = "PurchaseCash",
                DocumentSubType = "PointTopUp",
                Description = "เติม point",
                TotalPrice = amountDouble,
                NetAmount = amountDouble,
                TotalWithVat = amountDouble,
                GrandTotal = amountDouble,
                Items = new List<MAccountDocItem>
                {
                    new MAccountDocItem
                    {
                        ProductType = "Custom",
                        ProductDesc = "เติม point",
                        Quantity = 1,
                        UnitPrice = amountDouble,
                        TotalPrice = amountDouble,
                        NetAmount = amountDouble,
                    },
                },
            };

            var addResult = await _accountDocService.AddAccountDoc(orgId, doc);
            if (addResult.Status != "OK" || addResult.AccountDoc?.Id == null)
            {
                return addResult;
            }

            var accountDocId = addResult.AccountDoc.Id.ToString()!;

            var qrResult = await _paymentGatewayService.GenerateQR("global", gateway.Id.ToString()!, new PaymentGatewayQrRequest
            {
                Ref1 = accountDocId,
                Ref2 = "Point Purchase",
                Ref3 = orgId,
                Payer = payerEmail,
                Amount = amount,
            });

            if (qrResult.Status != "OK")
            {
                return await _accountDocService.RejectAccountDocById(orgId, accountDocId, qrResult.Description);
            }

            // ระบุ key เป็น camelCase ตรงๆ เพราะเรียก JsonSerializer.Serialize() ตรงๆ แบบนี้ไม่ใช้ค่า camelCase ของ Program.cs (ใช้ได้แค่ตอนผ่าน MVC pipeline)
            var paramsJson = JsonSerializer.Serialize(new
            {
                qrCode = qrResult.QrCode,
                qrCodeImageBase64 = qrResult.QrCodeImageBase64,
                paymentUrl = qrResult.PaymentUrl,
                externalPaymentRequestId = qrResult.ExternalPaymentRequestId,
                generatedAmount = qrResult.GeneratedAmount,
                payinBankCode = qrResult.PayInBankCode,
                payinBankAccountNo = qrResult.PayInBankAccountNo,
                payinBankAccountName = qrResult.PayInBankAccountName,
                payinPromptPayId = qrResult.PayInPromptPayId,
                slipUploadUrl = qrResult.SlipUploadUrl,
                paymentStatusUrl = qrResult.PaymentStatusUrl,
                expireAt = qrResult.ExpireAt,
                websocketPath = qrResult.WebsocketPath,
                sessionId = qrResult.SessionId,
                gatewayBaseUrl = qrResult.GatewayBaseUrl,
            });

            return await _accountDocService.UpdateAccountDocParamsById(orgId, accountDocId, paramsJson);
        }
    }
}
