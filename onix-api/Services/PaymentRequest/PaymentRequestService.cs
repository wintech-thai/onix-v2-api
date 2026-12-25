using Its.Onix.Api.Models;
using Its.Onix.Api.Database;
using Its.Onix.Api.Database.Repositories;
using Its.Onix.Api.ViewsModels;
using Its.Onix.Api.ModelsViews;
using Its.Onix.Api.Utils;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Its.Onix.Api.Services
{
    public class PaymentRequestService : BaseService, IPaymentRequestService
    {
        //ธนาคารที่ support การสร้าง QR payment ตอนนี้ - ถ้าจะเพิ่มธนาคารอื่นในอนาคต แค่เพิ่มเข้า array นี้ (ไม่ต้องแก้ logic เดิม)
        private static readonly string[] allowedQrProvider = ["PP", "SCB"];

        private readonly IPaymentRequestRepository? repository = null;
        private readonly IPaymentTransactionRepository? _paymentTransactionRepo = null;
        private readonly IBankAccountRepository? _bankAccountRepo = null;
        private readonly IPointService? _pointService = null;
        private readonly IRedisHelper _redis;
        private readonly IJobService? _jobService = null;
        private readonly IDataContext? context = null;
        private readonly IRiskPolicyRepository? _riskPolicyRepo = null;
        private readonly IIocRepository? _iocRepo = null;

        public PaymentRequestService(
            IPaymentRequestRepository repo,
            IPaymentTransactionRepository paymentTxRepo,
            IBankAccountRepository bankAcctRepo,
            IRedisHelper redis,
            IJobService jobService,
            IPointService pointService,
            IDataContext dataContext,
            IRiskPolicyRepository riskPolicyRepo,
            IIocRepository iocRepo) : base()
        {
            repository = repo;
            _paymentTransactionRepo = paymentTxRepo;
            _bankAccountRepo = bankAcctRepo;
            _pointService = pointService;
            _redis = redis;
            _jobService = jobService;
            context = dataContext;
            _riskPolicyRepo = riskPolicyRepo;
            _iocRepo = iocRepo;
        }

        public async Task<MVPaymentRequest> GetPaymentRequestById(string orgId, string paymentRequestId)
        {
            repository!.SetCustomOrgId(orgId);

            var r = new MVPaymentRequest()
            {
                Status = "OK",
                Description = "Success"
            };

            if (!ServiceUtils.IsGuidValid(paymentRequestId))
            {
                r.Status = "UUID_INVALID";
                r.Description = $"Payment Request ID [{paymentRequestId}] format is invalid";

                return r;
            }

            var result = await repository!.GetPaymentRequestById(paymentRequestId);
            if (result == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Payment Request ID [{paymentRequestId}] not found for the organization [{orgId}]";

                return r;
            }

            if (orgId != "global")
            {
                //Filter ว่า data ที่ส่งออกไปต้องเป็นของ orgId นั้น ๆ เท่าน้้น
                if (result.OrgId != orgId)
                {
                    r.Status = "ERROR_DATA_NOT_OWN_BY_ORG_ID";
                    r.Description = $"Payment Request ID [{paymentRequestId}] own by organization [{orgId}] --> [{result.OrgId}]";

                    return r;
                }
            }

            try
            {
                result.ResponseDataObj = JsonSerializer.Deserialize<MPaymentResponse>(result.ResponseData!);
            }
            catch
            {
                result.ResponseDataObj = null;
            }

            List<string> lines;
            try
            {
                lines = JsonSerializer.Deserialize<List<string>>(result.ProcessingMessages!) ?? [];
            }
            catch (Exception ex)
            {
                Console.WriteLine($"ERROR - [{ex.Message}]");
                lines = [];
            }

            List<MPartialPayout> partialPayoutTxs;
            try
            {
                partialPayoutTxs = JsonSerializer.Deserialize<List<MPartialPayout>>(result.PartialPayoutHistory!) ?? [];
            }
            catch
            {
                partialPayoutTxs = [];
            }

            result.PartialPayouts = partialPayoutTxs;
            result.ProcessingSteps = lines;

            result.ResponseData = "";
            result.ProcessingMessages = "";
            result.PartialPayoutHistory = "";
            result.PayInSlipUploads = null; // ข้อมูลใหญ่ ดึงแยกผ่าน GetPayInSlipUploads
            result.PayOutSlipUploads = null; // ข้อมูลใหญ่ ดึงแยกผ่าน GetPayOutSlipUploads

            //เฉพาะ Admin (orgId == "global") และเฉพาะ PayOut เท่านั้น เช็คชื่อบัญชีปลายทาง (ที่เราจะโอนเงินออกไป) กับ IoC (Type=PayerName) ว่า Suspicious/Malicious มั้ย
            //หมายเหตุ: สำหรับ PayOut request ชื่อบัญชีปลายทางคือ PayinBankAccountName(Override) ไม่ใช่ PayoutBankAccountName (ตัวนั้นคือบัญชีต้นทางของแพลตฟอร์มเอง)
            var destinationAccountName = result.IsPayInBankAccountOverride ? result.PayinBankAccountNameOverride : result.PayinBankAccountName;
            if (orgId == "global" && result.Direction == "PayOut" && !string.IsNullOrWhiteSpace(destinationAccountName))
            {
                var normalizedName = NormalizePayerNameForIocSearch(destinationAccountName);
                if (!string.IsNullOrEmpty(normalizedName))
                {
                    _iocRepo!.SetCustomOrgId("global");
                    var candidates = await _iocRepo!.GetIocsV2(new VMIoc { IocType = "PayerName", FullTextSearch = normalizedName, Limit = 50, Offset = 1 });
                    r.PayoutDestinationNameIocMatches = candidates
                        .Where(c => string.Equals(NormalizePayerNameForIocSearch(c.IocValue), normalizedName, StringComparison.OrdinalIgnoreCase))
                        .ToList();
                }
            }

            r.PaymentRequest = result;

            return r;
        }

        //ตัดคำนำหน้าชื่อไทย/อังกฤษที่พบบ่อยออกก่อนเทียบ เพื่อให้ match ได้แม้ IoC กับชื่อบัญชีปลายทางจะมี/ไม่มีคำนำหน้าไม่ตรงกัน
        private static readonly string[] PayerNameHonorifics =
        [
            "นาย", "นาง", "นางสาว", "น.ส.", "ด.ช.", "ด.ญ.",
            "Mr.", "Mrs.", "Ms.", "Miss", "Dr.",
        ];

        private static string NormalizePayerNameForIocSearch(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return "";
            }

            var result = name.Trim();
            foreach (var honorific in PayerNameHonorifics)
            {
                if (result.StartsWith(honorific, StringComparison.OrdinalIgnoreCase))
                {
                    result = result[honorific.Length..].Trim();
                    break;
                }
            }

            return result;
        }

        //เช็คสถานะ payment กับ SCB ตรง ๆ แทนรอ webhook
        public async Task<MVScbInquiryResult> InquireScbPaymentStatus(string orgId, string paymentRequestId)
        {
            repository!.SetCustomOrgId(orgId);
            _bankAccountRepo!.SetCustomOrgId("global");

            var r = new MVScbInquiryResult()
            {
                Status = "OK",
                Description = "Success",
            };

            if (!ServiceUtils.IsGuidValid(paymentRequestId))
            {
                r.Status = "UUID_INVALID";
                r.Description = $"Payment Request ID [{paymentRequestId}] format is invalid";

                return r;
            }

            var pr = await repository!.GetPaymentRequestById(paymentRequestId);
            if (pr == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Payment Request ID [{paymentRequestId}] not found";

                return r;
            }

            if (pr.QrProvider != "SCB")
            {
                r.Status = "BANK_PROVIDER_NOT_SUPPORT";
                r.Description = $"Payment Request [{paymentRequestId}] is not a SCB payment (QrProvider=[{pr.QrProvider}])";

                return r;
            }

            if (string.IsNullOrEmpty(pr.PayinBankAccountId))
            {
                r.Status = "ERROR_NO_PAYIN_ACCOUNT";
                r.Description = $"Payment Request [{paymentRequestId}] has no pay-in bank account assigned";

                return r;
            }

            var bankAccount = await _bankAccountRepo!.GetBankAccountById(pr.PayinBankAccountId);
            if (bankAccount == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Bank account [{pr.PayinBankAccountId}] not found";

                return r;
            }

            var transactionDate = (pr.CreatedDate ?? DateTime.UtcNow).ToString("yyyy-MM-dd");
            var qrGenerator = new QrGeneratorSCB(pr, bankAccount, _redis);
            var inquiryResult = await qrGenerator.InquireAsync(transactionDate);

            r.Status = inquiryResult.Status;
            r.Description = inquiryResult.Description;
            r.RawResponse = inquiryResult.RawResponse;

            return r;
        }

        private double? GetGeneratedAmount(MPaymentRequest paymentRequest, MMerchant merchant, MBankAccount bankAccount)
        {
            var amt = paymentRequest.RequestedAmount;
            if (amt == null)
            {
                return 0;
            }
/*
            if (merchant.RandomDecimal == false)
            {
                return amt;
            }
*/
            //ควบคุมการ random decimal จาก bankaccount แทนที่ระดับ merchant 
            if ((bankAccount.IsRandomCent == null) || (bankAccount.IsRandomCent == false))
            {
                //ดูต่อว่าจะทำ DecimalAction อย่างไร
                var action = bankAccount.DecimalAction;
                action ??= "";

                amt = ServiceUtils.GenerateIntAmount(action, amt);
                return amt;
            }

            // merchant.RandomDecimal is true or null
            // เอาเฉพาะเลขหน้าทศนิยม
            var integerPart = Math.Truncate(amt.Value);

            // random ทศนิยม 01-99
            var random = new Random();

            int decimalPart = 0;
            for (int i = 0; i < 3; i++)
            {
                //มันไม่ควรเกิน 3 ครั้งอยู่แล้วตรงนี้
                decimalPart = random.Next(1, 100);
                if (decimalPart % 10 != 0)
                {
                    break;
                }
            }

            var newAmt = integerPart + (decimalPart / 100.0);

            return Math.Round(newAmt, 2);
        }

        public async Task<MVPaymentRequest> UpdatePaymentRequestPayOut(string orgId, string paymentRequestId, MPaymentRequest paymentRequest, MBankAccount bankAccount, MMerchant merchant)
        {
            repository!.SetCustomOrgId(orgId); //ตรงนี้เป็น orgId ของ Merchant
            _bankAccountRepo!.SetCustomOrgId("global");

            var r = new MVPaymentRequest()
            {
                Status = "OK",
                Description = "Success",
            };

            var existing = await repository!.GetPaymentRequestById(paymentRequestId);
            if (existing == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Payment Request ID [{paymentRequestId}] not found for the organization [{orgId}]";

                return r;
            }

            if (existing.Status != "Pending")
            {
                r.Status = "INVALID_STATUS";
                r.Description = $"Payment Request ID [{paymentRequestId}] has invalid status [{existing.Status}] for update payout";

                return r;
            }

            paymentRequest.PayoutBankAccountName = bankAccount!.AccountName;
            paymentRequest.PayoutBankAccountNo = bankAccount.AccountNumber;
            paymentRequest.PayoutBankCode = bankAccount.BankCode;
            paymentRequest.PayoutPromptPayId = bankAccount.PromptPayId;
            paymentRequest.PayoutAccountType = bankAccount.AccountType;
            paymentRequest.PayoutAccountLevel = bankAccount.AccountLevel;
            paymentRequest.PayoutFeePct = merchant.PayinFeePct;
            paymentRequest.PayoutBankAccountId = bankAccount.Id.ToString();

            var result = await repository!.UpdatePayOutRequestById(paymentRequestId, paymentRequest);

            r.PaymentRequest = result;

            return r;
        }


        public async Task<MVPaymentRequest> UpdatePaymentRequestTransfer(string orgId, string paymentRequestId, MPaymentRequest paymentRequest, MBankAccount srcBa)
        {
            repository!.SetCustomOrgId(orgId); //ตรงนี้เป็น orgId ของ Merchant
            _bankAccountRepo!.SetCustomOrgId("global");

            var r = new MVPaymentRequest()
            {
                Status = "OK",
                Description = "Success",
            };

            var existing = await repository!.GetPaymentRequestById(paymentRequestId);
            if (existing == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Payment Request ID [{paymentRequestId}] not found for the organization [{orgId}]";

                return r;
            }

            if (existing.Status != "Pending")
            {
                r.Status = "INVALID_STATUS";
                r.Description = $"Payment Request ID [{paymentRequestId}] has invalid status [{existing.Status}] for update payout";

                return r;
            }

            paymentRequest.PayoutBankAccountName = srcBa!.AccountName;
            paymentRequest.PayoutBankAccountNo = srcBa.AccountNumber;
            paymentRequest.PayoutBankCode = srcBa.BankCode;
            paymentRequest.PayoutPromptPayId = srcBa.PromptPayId;
            paymentRequest.PayoutAccountType = srcBa.AccountType;
            paymentRequest.PayoutAccountLevel = srcBa.AccountLevel;
            paymentRequest.PayoutFeePct = 0;
            paymentRequest.PayoutBankAccountId = srcBa.Id.ToString();

            var result = await repository!.UpdateTransferRequestById(paymentRequestId, paymentRequest);

            r.PaymentRequest = result;

            return r;
        }

        public async Task<MVPaymentRequest> RejectPaymentRequestTransfer(string orgId, string paymentRequestId, MPaymentRequest paymentRequest)
        {
            repository!.SetCustomOrgId(orgId); //ตรงนี้เป็น global ได้
            _bankAccountRepo!.SetCustomOrgId("global");

            var r = new MVPaymentRequest()
            {
                Status = "OK",
                Description = "Success",
            };

            var existing = await repository!.GetPaymentRequestById(paymentRequestId);
            if (existing == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Payment Request ID [{paymentRequestId}] not found for the organization [{orgId}]";

                return r;
            }

            if (existing.Status != "Pending")
            {
                r.Status = "INVALID_STATUS";
                r.Description = $"Payment Request ID [{paymentRequestId}] has invalid status [{existing.Status}] for update payout";

                return r;
            }

            var result = await repository!.UpdatePaymentStatusRejectById(paymentRequestId, paymentRequest);
            r.PaymentRequest = result;

            return r;
        }


        public async Task<MVPaymentRequest> ApprovePaymentRequestTransfer(string orgId, string paymentRequestId, MPaymentRequest paymentRequest)
        {
            repository!.SetCustomOrgId(orgId); //ตรงนี้เป็น global ได้
            _bankAccountRepo!.SetCustomOrgId("global");

            var r = new MVPaymentRequest()
            {
                Status = "OK",
                Description = "Success",
            };

            var existing = await repository!.GetPaymentRequestById(paymentRequestId);
            if (existing == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Payment Request ID [{paymentRequestId}] not found for the organization [{orgId}]";

                return r;
            }

            if (existing.Status != "Pending")
            {
                r.Status = "INVALID_STATUS";
                r.Description = $"Payment Request ID [{paymentRequestId}] has invalid status [{existing.Status}] for update payout";

                return r;
            }

            var mvPtx = await ProcessTransferTx(existing.OrgId!, paymentRequest, existing);
            if (mvPtx.Status != "OK")
            {
                r.Status = mvPtx.Status;
                r.Description = mvPtx.Description;

                return r;
            }

            var srcBankAccount = await _bankAccountRepo!.GetBankAccountById(paymentRequest.PayoutBankAccountId!);
            if (srcBankAccount == null)
            {
                r.Status = "PAYOUT_BANK_ACCOUNT_NOT_FOUND";
                r.Description = $"Payout bank account ID [{paymentRequest.PayoutBankAccountId}] not found";

                return r;
            }

            paymentRequest.PayoutBankCode = srcBankAccount.BankCode;
            paymentRequest.PayoutBankAccountNo = srcBankAccount.AccountNumber;
            paymentRequest.PayoutBankAccountName = srcBankAccount.AccountName;
            paymentRequest.PayoutAccountType = srcBankAccount.AccountType;
            paymentRequest.PayoutPromptPayId = srcBankAccount.PromptPayId;
            paymentRequest.PayoutAccountLevel = srcBankAccount.AccountLevel;
            paymentRequest.PayoutFeePct = existing.PayoutFeePct;

            paymentRequest.PaymentTxId = mvPtx.PaymentTransaction!.Id.ToString();

            var result = await repository!.UpdatePaymentStatusApprovedById(paymentRequestId, paymentRequest);
            r.PaymentRequest = result;
            r.PayoutTransaction = mvPtx.PaymentTransaction;

            return r;
        }

        public async Task<MVPaymentRequest> RejectPaymentRequestPayOut(string orgId, string paymentRequestId, MPaymentRequest paymentRequest)
        {
            repository!.SetCustomOrgId(orgId); //ตรงนี้เป็น global ได้
            _bankAccountRepo!.SetCustomOrgId("global");

            var r = new MVPaymentRequest()
            {
                Status = "OK",
                Description = "Success",
            };

            var existing = await repository!.GetPaymentRequestById(paymentRequestId);
            if (existing == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Payment Request ID [{paymentRequestId}] not found for the organization [{orgId}]";

                return r;
            }

            if (existing.Status != "Pending")
            {
                r.Status = "INVALID_STATUS";
                r.Description = $"Payment Request ID [{paymentRequestId}] has invalid status [{existing.Status}] for update payout";

                return r;
            }

            //สร้าง job ได้ jobId มาก็เอาไป update ใน PaymentRequest record ได้เลย
            var jobType = "PaymentOut.Rejected";

            existing.Status = "Rejected";
            existing.StatusCode = paymentRequest.StatusCode;
            existing.StatusReason = paymentRequest.RejectReason; //ตอน payout reject เราเก็บ reason ไว้ใน field นี้

            var pmtRejectedJob = _jobService!.CreatePayOutRejectedJob(existing.OrgId!, jobType, existing);

            paymentRequest.JobId = pmtRejectedJob?.Id.ToString();

            //ยิง PaymentOut.Rejected event
            var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
            var stream = $"JobSubmitted:{environment}:{jobType}";
            var message = JsonSerializer.Serialize(pmtRejectedJob);
            var _ = await _redis.PublishMessageAsync(stream!, message);

            var result = await repository!.UpdatePaymentStatusRejectById(paymentRequestId, paymentRequest);
            r.PaymentRequest = result;

            return r;
        }

        public async Task<MVPaymentRequest> ApprovePaymentRequestPayOut(string orgId, string paymentRequestId, MPaymentRequest paymentRequest)
        {
            repository!.SetCustomOrgId(orgId); //ตรงนี้เป็น global ได้
            _bankAccountRepo!.SetCustomOrgId("global");

            var r = new MVPaymentRequest()
            {
                Status = "OK",
                Description = "Success",
            };

            var existing = await repository!.GetPaymentRequestById(paymentRequestId);
            if (existing == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Payment Request ID [{paymentRequestId}] not found for the organization [{orgId}]";

                return r;
            }

            if (existing.Status != "Pending")
            {
                r.Status = "INVALID_STATUS";
                r.Description = $"Payment Request ID [{paymentRequestId}] has invalid status [{existing.Status}] for update payout";

                return r;
            }

            var srcBankAccount = await _bankAccountRepo!.GetBankAccountById(paymentRequest.PayoutBankAccountId!);
            if (srcBankAccount == null)
            {
                r.Status = "PAYOUT_BANK_ACCOUNT_NOT_FOUND";
                r.Description = $"Payout bank account ID [{paymentRequest.PayoutBankAccountId}] not found";

                return r;
            }

            paymentRequest.PayoutBankCode = srcBankAccount.BankCode;
            paymentRequest.PayoutBankAccountNo = srcBankAccount.AccountNumber;
            paymentRequest.PayoutBankAccountName = srcBankAccount.AccountName;
            paymentRequest.PayoutAccountType = srcBankAccount.AccountType;
            paymentRequest.PayoutPromptPayId = srcBankAccount.PromptPayId;
            paymentRequest.PayoutAccountLevel = srcBankAccount.AccountLevel;
            paymentRequest.PayoutFeePct = existing.PayoutFeePct;
            paymentRequest.PayoutIsWithdrawal = existing.PayoutIsWithdrawal;

            paymentRequest.PayoutFeePayer = existing.PayoutFeePayer;
            existing.Status = "Approved";
            var mvPtx = await ProcessPayoutTx(existing.OrgId!, paymentRequest, existing);
            if (mvPtx.Status != "OK")
            {
                r.Status = mvPtx.Status;
                r.Description = mvPtx.Description;

                return r;
            }

            paymentRequest.PaymentTxId = mvPtx.PaymentTransaction!.Id.ToString();

            var result = await repository!.UpdatePaymentStatusApprovedById(paymentRequestId, paymentRequest);
            r.PaymentRequest = result;
            r.PayoutTransaction = mvPtx.PaymentTransaction;

            return r;
        }

        private async Task<MVPaymentTransaction> ProcessPayoutTx(string orgId,
            MPaymentRequest paymentRequest,
            MPaymentRequest existing)
        {
            _paymentTransactionRepo!.SetCustomOrgId(orgId); //ให้เป็นของ orgId ของ merchant
            var mvPt = new MVPaymentTransaction()
            {
                Status = "OK",
                Description = "Success",
            };

            //1. ชำระเต็มตาม payout request : ใช้ค่า TxAmount = existing.RequestedAmount
            //2. ชำระเต็มแต่มาทาง P2P : ใช้ค่า TxAmount = existing.PayOutTotalAmountDecimalP2P (ค่าคงเหลือที่ต้องจ่าย ควรต้องเป็น 0)
            //3. ชำระบางส่วนผ่าน P2P แล้วมาชำระเต็มผ่าน payout request : ใช้ค่า TxAmount = existing.PayOutTotalAmountDecimalP2P

            var actualAmount = existing.RequestedAmount; //ยอดเต็มไม่มีการทำ partial pay ผ่าน P2P
            actualAmount ??= 0;

            var payoutAmountWithP2P = (double?) existing.PayOutTotalAmountDecimalP2P; //ยอดคงเหลือหลังจากชำระบางส่วนผ่าน P2P แล้ว
            payoutAmountWithP2P ??= actualAmount; //ถ้าเป็น null หมายถึงไม่มีการชำระจ่ายแบบ P2P เข้ามาเลย ให้ใช้ยอดเต็มตาม payout request

            if (payoutAmountWithP2P >= 0)
            {
                //มีการชำระจ่ายบางส่วนแบบ P2P เข้ามาแล้ว
                actualAmount = payoutAmountWithP2P;
            }

            var pt = new MPaymentTransaction
            {
                Status = "Approved",
                Direction = "PayOut",
                Currency = "THB",
                TxAmount = (double) actualAmount,
                TxAmountDecimal = (decimal) actualAmount,
                FromBankAccountNo = existing.PayoutBankAccountNo,
                FromBankCode = existing.PayoutBankCode,
                PayOutFeePct = existing.PayoutFeePct,
                PaymentRequestId = existing.Id.ToString(),
                PayoutIsWithdrawal = existing.PayoutIsWithdrawal,

                RefId1 = existing.RefId1,
                RefId2 = existing.RefId2,
                RefId3 = existing.RefId3,
            };

            pt.PayOutFee = (double) Math.Round((decimal) (pt.TxAmount * existing.PayoutFeePct! / 100.0), 2, MidpointRounding.AwayFromZero);
            pt.PayoutFeeDecimal = (decimal) pt.PayOutFee!;

            //หักออกจากบัญชีปลายทางเลย
            decimal? merchantDeductFee;
            if (existing.PayoutFeePayer != "Merchant")
            {
                //หักออกตอนโอนไปปลายทางเลย
                pt.PayOutTotalAmount = pt.TxAmount - pt.PayOutFee;
                pt.PayOutTotalAmountDecimal = pt.TxAmountDecimal - pt.PayoutFeeDecimal;
                merchantDeductFee = 0;
            }
            else
            {
                pt.PayOutTotalAmount = pt.TxAmount;
                pt.PayOutTotalAmountDecimal = pt.TxAmountDecimal;
                merchantDeductFee = pt.PayoutFeeDecimal;
            }

            pt.TxIsPeerToPeer = false;
            pt.PayoutFeePayer = paymentRequest.PayoutFeePayer;

            pt.PayOutBankCode = paymentRequest.PayoutBankCode;
            pt.PayOutBankAccountNo = paymentRequest.PayoutBankAccountNo;
            pt.PayOutBankAccountName = paymentRequest.PayoutBankAccountName;
            pt.PayOutBankAccountId = paymentRequest.PayoutBankAccountId;
            pt.PayOutPromptPayId = paymentRequest.PayoutPromptPayId;

            pt.PayInBankCode = existing.PayinBankCode;
            pt.PayInBankAccountNo = existing.PayinBankAccountNo;
            pt.PayInBankAccountName = existing.PayinBankAccountName;
            pt.PayInPromptPayId = existing.PayinPromptPayId;

            if (existing.IsPayInBankAccountOverride)
            {
                //บัญชีปลายทาง override มาจาก merchant
                pt.PayInBankCode = existing.PayinBankCodeOverride;
                pt.PayInBankAccountNo = existing.PayinBankAccountNoOverride;
                pt.PayInBankAccountName = existing.PayinBankAccountNameOverride;
                pt.PayInPromptPayId = existing.PayinPromptPayIdOverride;
            }

            pt.MerchantId = existing.MerchantId;
            pt.FeeDeductionSource = existing.FeeDeductionSource;

            var srcBankAccountId = paymentRequest.PayoutBankAccountId!; //อันนี้คือ bank account ที่เป็น pool กลาง
            var dstBankAccountId = paymentRequest.PayinBankAccountId!; //อันนี้คือ bank account ของ merchant ที่จะเอาเงินเข้าไปให้

            var mcWallet = await _pointService!.GetWalletByMerchantId(orgId, existing.MerchantId!);
            if (mcWallet!.Status != "OK")
            {
                mvPt.Status = mcWallet.Status;
                mvPt.Description = $"Failed to get merchant wallet, MerchantId=[{existing.MerchantId}]";
                return(mvPt);
            }

            var baWallet = await _pointService!.GetWalletByBankAccountId("global", paymentRequest.PayoutBankAccountId!);
            if (baWallet!.Status != "OK")
            {
                mvPt.Status = baWallet.Status;
                mvPt.Description = $"Failed to get bank account wallet, BankAccountId=[{paymentRequest.PayoutBankAccountId}]";
                return(mvPt);
            }

            var merchantWallet = mcWallet.Wallet;
            var bankWallet = baWallet.Wallet;

            //ถ้ามีค่าธรรมเนียมและตั้งค่า FeeDeductionSource เป็น PointWallet ให้แยกหักค่าธรรมเนียมออกจาก Point Wallet
            //เงินต้นของ payout ยังคงหักจาก Merchant Wallet เหมือนเดิมเสมอ (ไม่เกี่ยวกับ FeeDeductionSource)
            var useFeePointWallet = (merchantDeductFee > 0) && (existing.FeeDeductionSource == "PointWallet");
            var merchantDeductAmt = useFeePointWallet ? pt.TxAmountDecimal : pt.TxAmountDecimal + merchantDeductFee;
            var merchantCurrentBalance = merchantWallet!.PointBalanceDecimal;
            var bankAccountDeductAmt = pt.PayOutTotalAmountDecimal;
            var bankAccountCurrentBalance = bankWallet!.PointBalanceDecimal;

            MVWallet? feeWallet = null;
            if (useFeePointWallet)
            {
                feeWallet = await _pointService!.GetWalletByRefIdAndType(orgId, existing.MerchantId!, "MerchantPoint");
                if (feeWallet!.Status != "OK")
                {
                    mvPt.Status = feeWallet.Status;
                    mvPt.Description = $"Failed to get point wallet, MerchantId=[{existing.MerchantId}]";
                    return mvPt;
                }
            }

            //ทำการเช็ค ยอด balance ของ merchant และ bank account ที่โอนออกด้วยว่าพอหรือไม่ ถ้าไม่พอก็ต้อง reject การจ่ายเงินออกครั้งนี้ไปเลย
            if (merchantCurrentBalance < merchantDeductAmt)
            {
                mvPt.Status = "ERROR_INSUFFICIENT_BALANCE";
                mvPt.Description = $"Merchant wallet has insufficient balance, MerchantId=[{existing.MerchantId}], WalletId=[{merchantWallet.Id}], CurrentBalance=[{merchantCurrentBalance}], RequiredAmount=[{merchantDeductAmt}]";
                return mvPt;
            }

            if (useFeePointWallet && (feeWallet!.Wallet!.PointBalanceDecimal < merchantDeductFee))
            {
                mvPt.Status = "ERROR_INSUFFICIENT_BALANCE";
                mvPt.Description = $"Point wallet has insufficient balance for fee, MerchantId=[{existing.MerchantId}], WalletId=[{feeWallet.Wallet.Id}], CurrentBalance=[{feeWallet.Wallet.PointBalanceDecimal}], RequiredAmount=[{merchantDeductFee}]";
                return mvPt;
            }

            if (bankAccountCurrentBalance < bankAccountDeductAmt)
            {
                mvPt.Status = "ERROR_INSUFFICIENT_BALANCE";
                mvPt.Description = $"Bank account has insufficient balance, BankAccountId=[{bankWallet.Id}], CurrentBalance=[{bankAccountCurrentBalance}], RequiredAmount=[{bankAccountDeductAmt}]";
                return mvPt;
            }

            //===== Start update point wallet ===
            var pointTx1 = new MPointTx()
            {
                WalletId = merchantWallet!.Id.ToString(),

                TxAmount =  (long) Math.Floor((decimal) pt.TxAmount!), //เอาส่วนจำนวนเต็มมาเท่านั้น
                //TxAmountDecimal ตรงนี้จะเป็นค่าที่แจ้งโอนออก
                TxAmountDecimal = merchantDeductAmt,

                Tags = $"PayOutRequestId=[{existing.Id}]" + (!string.IsNullOrEmpty(pt.RefId1) ? $", RefId1=[{pt.RefId1}]" : ""),
                Tags2 = $"IsWithdrawal=[{pt.PayoutIsWithdrawal}]",
            };
            await _pointService!.DeductPoint(orgId, pointTx1);

            if (useFeePointWallet)
            {
                //หักค่าธรรมเนียมแยกออกจาก Point Wallet ของ merchant
                var pointTxFee = new MPointTx()
                {
                    WalletId = feeWallet!.Wallet!.Id.ToString(),
                    TxAmount = (long) Math.Floor((decimal) merchantDeductFee!),
                    TxAmountDecimal = merchantDeductFee,
                    Tags = $"PayOutRequestId=[{existing.Id}], FeeDeduction=[true]" + (!string.IsNullOrEmpty(pt.RefId1) ? $", RefId1=[{pt.RefId1}]" : ""),
                };
                var feeDeductVm = await _pointService!.DeductPoint(orgId, pointTxFee);
                if (feeDeductVm.Status != "OK")
                {
                    mvPt.Status = feeDeductVm.Status;
                    mvPt.Description = $"Failed to deduct fee from Point Wallet, MerchantId=[{existing.MerchantId}], {feeDeductVm.Description}";
                    return mvPt;
                }
            }

            var pointTx2 = new MPointTx()
            {
                WalletId = bankWallet!.Id.ToString(),

                TxAmount =  0, //นับจำนวนครั้ง
                //TxAmountDecimal ตรงนี้จะเป็นค่าที่โอนเข้าจริง ๆ ซึ่งจะต้องเป็นจำนวนเงินที่หักค่าธรรมเนียมออกไปแล้ว
                TxAmountDecimal = bankAccountDeductAmt,

                Tags = $"PayOutRequestId=[{existing.Id}]" + (!string.IsNullOrEmpty(pt.RefId1) ? $", RefId1=[{pt.RefId1}]" : ""),
            };
            var pointVm = await _pointService!.DeductPoint("global", pointTx2);
            if (pointVm.Status != "OK")
            {
                mvPt.Status = pointVm.Status;
                mvPt.Description = $"{pointVm.Description}, [{bankWallet.PointBalanceDecimal}], [{bankWallet.PointBalance}] WalletId=[{bankWallet.Id}], amount=[{pointTx2.TxAmountDecimal}]";
                return mvPt;
            }

            //===== End update point wallet ===

            //Notify payment.success และ payout.success กลับไปหา merchant ด้วย
            var jobType2 = "PaymentOut.Success";
            var pmtSuccessJob2 = _jobService!.CreatePayOutSuccessJob(existing.OrgId!, jobType2, pt, existing!);
            pt.JobId = pmtSuccessJob2?.Id.ToString();

            pt.PayInBankAccountId = dstBankAccountId; //ของ merchant
            pt.PayOutBankAccountId = srcBankAccountId; //ของ pool กลาง

            var mpt = await _paymentTransactionRepo!.AddPaymentTransaction(pt);
            mvPt.PaymentTransaction = mpt;


            //ยิง PaymentOut.Success event
            var environment2 = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
            var stream2 = $"JobSubmitted:{environment2}:{jobType2}";
            var message2 = JsonSerializer.Serialize(pmtSuccessJob2);
            var _3 = await _redis.PublishMessageAsync(stream2!, message2);

            return mvPt;
        }

        private async Task<MVPaymentTransaction> ProcessTransferTx(string orgId, 
            MPaymentRequest paymentRequest, 
            MPaymentRequest existing)
        {
            _paymentTransactionRepo!.SetCustomOrgId(orgId); //ให้เป็นของ orgId ของ merchant
            var mvPt = new MVPaymentTransaction()
            {
                Status = "OK",
                Description = "Success",
            };

            var pt = new MPaymentTransaction
            {
                Status = "Approved",
                Direction = "Transfer",
                Currency = "THB",
                TxAmount = (double) existing.RequestedAmount!,
                TxAmountDecimal = (decimal) existing.RequestedAmount!,
                FromBankAccountNo = existing.PayoutBankAccountNo,
                FromBankCode = existing.PayoutBankCode,
                PayOutFeePct = 0, //ไม่มีค่าธรรมเนียม
                PaymentRequestId = existing.Id.ToString(),
            };

            pt.PayOutFee = (double) Math.Round((decimal) (pt.TxAmount * existing.PayoutFeePct! / 100.0), 2, MidpointRounding.AwayFromZero);
            pt.PayOutTotalAmount = pt.TxAmount - pt.PayOutFee;

            pt.PayoutFeeDecimal = (decimal) pt.PayOutFee!;
            pt.PayOutTotalAmountDecimal = pt.TxAmountDecimal - pt.PayoutFeeDecimal;

            pt.PayOutBankAccountId = paymentRequest.PayoutBankAccountId;
            pt.PayOutBankCode = paymentRequest.PayoutBankCode;
            pt.PayInBankAccountNo = paymentRequest.PayinBankAccountNo;
            pt.PayInBankAccountName = paymentRequest.PayinBankAccountName;

            pt.MerchantId = existing.MerchantId;

            var srcBankAccountId = paymentRequest.PayoutBankAccountId!; //อันนี้คือ bank account ที่เป็น pool กลาง
            var dstBankAccountId = existing.PayinBankAccountId!; //อันนี้คือ bank account ของ merchant ที่จะเอาเงินเข้าไปให้


            var baWallet = await _pointService!.GetWalletByBankAccountId("global", paymentRequest.PayoutBankAccountId!);
            if (baWallet!.Status != "OK")
            {
                mvPt.Status = baWallet.Status;
                mvPt.Description = $"Failed to get bank account wallet, BankAccountId=[{paymentRequest.PayoutBankAccountId}]";
                return(mvPt);
            }

            var bankWallet = baWallet.Wallet;

            var bankAccountDeductAmt = pt.PayOutTotalAmountDecimal;
            var bankAccountCurrentBalance = bankWallet!.PointBalanceDecimal;

            if (bankAccountCurrentBalance < bankAccountDeductAmt)
            {
                mvPt.Status = "ERROR_INSUFFICIENT_BALANCE";
                mvPt.Description = $"Bank account has insufficient balance, BankAccountId=[{bankWallet.Id}], CurrentBalance=[{bankAccountCurrentBalance}], RequiredAmount=[{bankAccountDeductAmt}]";
                return mvPt;
            }

            //===== Start : update point wallet ===            
            var pointTx2 = new MPointTx()
            {
                WalletId = bankWallet!.Id.ToString(),

                TxAmount =  0, //นับจำนวนครั้ง
                //TxAmountDecimal ตรงนี้จะเป็นค่าที่โอนเข้าจริง ๆ ซึ่งจะต้องเป็นจำนวนเงินที่หักค่าธรรมเนียมออกไปแล้ว
                TxAmountDecimal = bankAccountDeductAmt,

                Tags = $"TransferRequestId=[{existing.Id.ToString()}]",
            };
            var pointVm = await _pointService!.DeductPoint("global", pointTx2);
            if (pointVm.Status != "OK")
            {
                mvPt.Status = pointVm.Status;
                mvPt.Description = $"{pointVm.Description}, [{bankWallet.PointBalanceDecimal}], [{bankWallet.PointBalance}] WalletId=[{bankWallet.Id}], amount=[{pointTx2.TxAmountDecimal}]";
                return mvPt;
            }
            //===== End : update point wallet ===


            pt.PayInBankAccountId = dstBankAccountId; //Transit bank account
            pt.PayOutBankAccountId = srcBankAccountId; //ของ pool กลาง

            var mpt = await _paymentTransactionRepo!.AddPaymentTransaction(pt);
            mvPt.PaymentTransaction = mpt;

            return mvPt;
        }

        public async Task<MVPaymentRequest> AddPaymentRequestTransfer(string orgId, MPaymentRequest paymentRequest, MBankAccount destBa, MBankAccount srcBa)
        {
            repository!.SetCustomOrgId(orgId); //global
            _bankAccountRepo!.SetCustomOrgId("global");

            var r = new MVPaymentRequest()
            {
                Status = "OK",
                Description = "Success",
            };

            if (string.IsNullOrEmpty(paymentRequest.RefId1))
            {
                r.Status = "REF_ID_MISSING";
                r.Description = $"Ref ID is missing!!!";

                return r;
            }

            var isRefIdExist = await repository!.IsRefIdExist(paymentRequest.RefId1);
            if (isRefIdExist)
            {
                r.Status = "REF_ID_DUPLICATE";
                r.Description = $"Ref ID [{paymentRequest.RefId1}] is duplicate!!!";

                return r;
            }

            if (paymentRequest.Currency != "THB")
            {
                r.Status = "CURRENCY_NOT_SUPPORT";
                r.Description = $"Currency [{paymentRequest.Currency}] not currently support, only THB is allowed.";

                return r;
            }

            if (paymentRequest.QrProvider != "PP") //PromptPay
            {
                //ตอนนี้ support แค่ PromptPay
                r.Status = "BANK_PROVIDER_NOT_SUPPORT";
                r.Description = $"Provider [{paymentRequest.QrProvider}] not currently support, only PP is allowed.";

                return r;
            }

            if (paymentRequest.RequestedAmount <= 0)
            {
                r.Status = "INVALID_PAYMENT_AMOUNT";
                r.Description = $"Request amount [{paymentRequest.RequestedAmount}] must be greater than 0.00";

                return r;
            }

            paymentRequest.ResponseData = "{}";
            paymentRequest.ProcessingMessages = "[]";

            //Logic สำหรับการสร้าง QR payment ตรงนี้
            paymentRequest.Status = "Pending";
            paymentRequest.Direction = "Transit";

            //ต่อให้เป็น Transit เราก็จะใช้ฟีลด์ที่ขึ้นต้นด้วย PayinXXX
            paymentRequest.PayinBankAccountName = destBa.AccountName;
            paymentRequest.PayinBankAccountNo = destBa.AccountNumber;
            paymentRequest.PayinBankCode = destBa.BankCode;
            paymentRequest.PayinPromptPayId = destBa.PromptPayId;
            paymentRequest.PayinAccountType = destBa.AccountType;
            paymentRequest.PayinAccountLevel = destBa.AccountLevel;
            paymentRequest.PayInFeePct = 0;
            paymentRequest.PayinBankAccountId = destBa.Id.ToString();
            paymentRequest.PayoutFeePct = 0;
            paymentRequest.GeneratedAmount = paymentRequest.RequestedAmount;

            var requestAmt = paymentRequest.RequestedAmount ?? 0;
            var payoutFee = Math.Round((decimal) (requestAmt * paymentRequest.PayoutFeePct! / 100.0), 2, MidpointRounding.AwayFromZero);

            paymentRequest.PayOutTotalAmountDecimal = ((decimal) requestAmt) - payoutFee;
            paymentRequest.PayoutFeeDecimal = payoutFee;

            //บัญชีต้นทาง
            paymentRequest.PayoutBankAccountName = srcBa.AccountName;
            paymentRequest.PayoutBankAccountNo = srcBa.AccountNumber;
            paymentRequest.PayoutBankCode = srcBa.BankCode;
            paymentRequest.PayoutPromptPayId = srcBa.PromptPayId;
            paymentRequest.PayoutAccountType = srcBa.AccountType;
            paymentRequest.PayoutAccountLevel = srcBa.AccountLevel;
            paymentRequest.PayInFeePct = 0;
            paymentRequest.PayoutBankAccountId = srcBa.Id.ToString();
   
            //สร้าง QR
            IQrGenerator qrGenerator;
            QrGeneratorResult? qrResult = null;
            if (destBa.AccountType == "PromptPay")
            {
                var tmpPr = new MPaymentRequest()
                {
                    RefId = paymentRequest.RefId,
                    RefId1 = paymentRequest.RefId1,
                    GeneratedAmount = (double) paymentRequest.PayOutTotalAmountDecimal,
                };

                qrGenerator = new QrGeneratorPromptPay(tmpPr, destBa);
                qrResult = qrGenerator.Generate();
            }
            paymentRequest.QrCode = qrResult?.QrPayload;

            var result = await repository!.AddPaymentRequest(paymentRequest);

            r.PaymentRequest = result;

            return r;
        }

        public async Task<MVPaymentRequest> AddPaymentRequestPayOut(string orgId, MPaymentRequest paymentRequest, MMerchant merchant, MBankAccount bankAccount)
        {
            repository!.SetCustomOrgId(orgId); //ตรงนี้เป็น orgId ของ Merchant
            _bankAccountRepo!.SetCustomOrgId("global");

            var r = new MVPaymentRequest()
            {
                Status = "OK",
                Description = "Success",
            };

            if (string.IsNullOrEmpty(paymentRequest.RefId1))
            {
                r.Status = "REF_ID1_MISSING";
                r.Description = $"Ref ID1 is missing!!!";

                return r;
            }

            if (string.IsNullOrEmpty(bankAccount.AccountNumber))
            {
                r.Status = "BANK_ACCOUNT_NUMBER_MISSING";
                r.Description = $"Bank account number [BankAccountNo] is missing!!!";

                return r;
            }

            if (string.IsNullOrEmpty(bankAccount.AccountName))
            {
                r.Status = "BANK_ACCOUNT_NAME_MISSING";
                r.Description = $"Bank account name [BankAccountName] is missing!!!";

                return r;
            }

            var isRefIdExist = await repository!.IsRefIdExist(paymentRequest.RefId1);
            if (isRefIdExist)
            {
                r.Status = "REF_ID1_DUPLICATE";
                r.Description = $"Ref ID1 [{paymentRequest.RefId1}] is duplicate!!!";

                return r;
            }

            if (paymentRequest.Currency != "THB")
            {
                r.Status = "CURRENCY_NOT_SUPPORT";
                r.Description = $"Currency [{paymentRequest.Currency}] not currently support, only THB is allowed.";

                return r;
            }

            if (paymentRequest.QrProvider != "PP") //PromptPay
            {
                //ตอนนี้ support แค่ PromptPay
                r.Status = "BANK_PROVIDER_NOT_SUPPORT";
                r.Description = $"Provider [{paymentRequest.QrProvider}] not currently support, only PP is allowed.";

                return r;
            }

            if (paymentRequest.RequestedAmount <= 0)
            {
                r.Status = "INVALID_PAYMENT_AMOUNT";
                r.Description = $"Request amount [{paymentRequest.RequestedAmount}] must be greater than 0.00";

                return r;
            }

            //Validate ว่า amount เกิน range ของ merchant มั้ย
            var minAmt = merchant.PayoutMinAmount;
            var maxAmt = merchant.PayoutMaxAmount;
            var payoutRequestAmt = paymentRequest.RequestedAmount;
            var payoutRequestAmtDecimal = (decimal) payoutRequestAmt!;
            var mcId = merchant.Id.ToString();

            if ((payoutRequestAmt < minAmt) || (payoutRequestAmt > maxAmt))
            {
                r.Status = "ERROR_VALUE_NOT_IN_RANGE";
                r.Description = $"Amount [{payoutRequestAmt}] not in allow range -> [{minAmt}, {maxAmt}]";

                return r;
            }

            //TODO : Check merchant balance ว่าพอมั้ย ถ้าไม่พอก็ reject ไปเลย
            var mcWallet = await _pointService!.GetWalletByMerchantId(merchant.OrgId!, mcId!);
            if (mcWallet!.Status != "OK")
            {
                r.Status = "ERROR_WALLET_NOT_FOUND";
                r.Description = $"Wallet for merchant [{mcId}] [{merchant.OrgId}] not found";

                return r;
            }

            var wallet = mcWallet.Wallet!;
            wallet.PointBalanceDecimal ??= 0;

            if (wallet.PointBalanceDecimal < payoutRequestAmtDecimal)
            {
                r.Status = "ERROR_INSUFFICIENT_BALANCE";
                r.Description = $"Merchant wallet has insufficient balance, Merchant=[{merchant.OrgId}], CurrentBalance=[{wallet.PointBalanceDecimal}], RequiredAmount=[{payoutRequestAmt}]";

                return r;
            }

            paymentRequest.ResponseData = "{}";
            paymentRequest.ProcessingMessages = "[]";

            //Logic สำหรับการสร้าง QR payment ตรงนี้
            paymentRequest.Status = "Pending";
            paymentRequest.Direction = "PayOut";

            var bankAccountId = bankAccount.Id.ToString();
            if (!string.IsNullOrEmpty(bankAccountId))
            {
                paymentRequest.IsPayInBankAccountOverride = false;

                //ต่อให้เป็น PayOut เราก็จะใช้ฟีลด์ที่ขึ้นต้นด้วย PayinXXX
                paymentRequest.PayinBankAccountName = bankAccount.AccountName;
                paymentRequest.PayinBankAccountNo = bankAccount.AccountNumber;
                paymentRequest.PayinBankCode = bankAccount.BankCode;
                paymentRequest.PayinPromptPayId = bankAccount.PromptPayId;
                paymentRequest.PayinAccountType = bankAccount.AccountType;
                paymentRequest.PayinAccountLevel = bankAccount.AccountLevel;
            }
            else
            {
                //ส่งเข้ามาจาก merchant เอง
                paymentRequest.IsPayInBankAccountOverride = true;
                paymentRequest.PayinBankAccountNameOverride = bankAccount.AccountName;
                paymentRequest.PayinBankAccountNoOverride = bankAccount.AccountNumber;
                paymentRequest.PayinBankCodeOverride = bankAccount.BankCode;
                paymentRequest.PayinPromptPayIdOverride = bankAccount.PromptPayId;
                paymentRequest.PayinAccountTypeOverride = bankAccount.AccountType;
            }

            paymentRequest.PayInFeePct = merchant.PayinFeePct;
            paymentRequest.PayinBankAccountId = bankAccount.Id.ToString();
            paymentRequest.PayoutFeePct = merchant.PayoutFeePct;
            //MerchantWallet, PointWallet - ไว้ใช้ตอนหักค่าธรรมเนียม payout
            //MerchantOwn ต้องเป็น PointWallet เสมอ (บังคับที่นี่ด้วย เผื่อ merchant.PayOutFeeWalletSource ยังเป็น null ของเก่าที่ยังไม่เคย save ผ่านหน้า Admin)
            paymentRequest.FeeDeductionSource = (merchant.PayInBankCustodyType == "MerchantOwn") ? "PointWallet" : merchant.PayOutFeeWalletSource;
            paymentRequest.GeneratedAmount = paymentRequest.RequestedAmount;

            paymentRequest.PayoutPartialCountLimitP2P = merchant.PayoutPartialCountLimitP2P;
            paymentRequest.PayoutPartialCountLimitP2P ??= 0; //ถ้าเป็น null ให้ default เป็น 0 คือไม่ต้องเช็ค

            paymentRequest.PayoutSelectionTypeP2P = merchant.PayoutSelectionTypeP2P;
            if (string.IsNullOrEmpty(paymentRequest.PayoutSelectionTypeP2P))
            {
                paymentRequest.PayoutSelectionTypeP2P = "AllowAll"; //ถ้าไม่เลือก ถือเป็น Allow All
            }

            var requestAmt = paymentRequest.RequestedAmount ?? 0;
            var payoutFee = Math.Round((decimal) (requestAmt * paymentRequest.PayoutFeePct! / 100.0), 2, MidpointRounding.AwayFromZero);

            if (paymentRequest.PayoutFeePayer != "Merchant")
            {
                //หักออกจากผู้โอน
                paymentRequest.PayOutTotalAmountDecimal = ((decimal) requestAmt) - payoutFee;
            }
            else
            {
                //เดี่ยวจะไปหักจาก merchant ทีหลัง
                paymentRequest.PayOutTotalAmountDecimal = ((decimal) requestAmt);
            }

            paymentRequest.PayoutFeeDecimal = payoutFee;

            //ต่อให้ยังไม่หักค่าธรรมเนียมจริง ๆ ตอนนี้ ก็ควรเช็คไว้ก่อนว่ามียอด balance พอหรือไม่ ถ้าหักค่าธรรมเนียมจาก Point Wallet
            if ((paymentRequest.PayoutFeePayer == "Merchant") && (payoutFee > 0) && (paymentRequest.FeeDeductionSource == "PointWallet"))
            {
                var merchantId = merchant.Id.ToString()!;
                var feeWallet = await _pointService!.GetWalletByRefIdAndType(orgId, merchantId, "MerchantPoint");
                var feeWalletBalance = feeWallet?.Wallet?.PointBalanceDecimal ?? 0;
                if ((feeWallet!.Status != "OK") || (feeWalletBalance < payoutFee))
                {
                    r.Status = "ERROR_INSUFFICIENT_BALANCE";
                    r.Description = $"Point wallet has insufficient balance for fee, MerchantId=[{merchantId}], CurrentBalance=[{feeWalletBalance}], RequiredAmount=[{payoutFee}]";
                    return r;
                }
            }

            //สร้าง QR
            IQrGenerator qrGenerator;
            QrGeneratorResult? qrResult = null;
            if (bankAccount.AccountType == "PromptPay")
            {
                var tmpPr = new MPaymentRequest()
                {
                    RefId = paymentRequest.RefId,
                    RefId1 = paymentRequest.RefId1,
                    GeneratedAmount = (double) paymentRequest.PayOutTotalAmountDecimal,
                };

                qrGenerator = new QrGeneratorPromptPay(tmpPr, bankAccount);
                qrResult = qrGenerator.Generate();
            }
            paymentRequest.QrCode = qrResult?.QrPayload;

            var result = await repository!.AddPaymentRequest(paymentRequest);

            r.PaymentRequest = result;

            return r;
        }

        private async Task<MTxBalance> GetMerchantCurrentDailyTxBalance(string orgId, MMerchant merchant)
        {
            var merchantId = merchant.Id.ToString()!;

            var cacheKey = CacheHelper.CreateMerchantDailyTxKey(orgId, merchantId);
            var cacheValue = await _redis!.GetObjectAsync<MTxBalance>(cacheKey);

            if (cacheValue == null)
            {
                cacheValue = new MTxBalance()
                {
                    TxAmount = 0,
                    TxCount = 0,
                };
            }

            return cacheValue;
        }

        public async Task<MVPaymentResponse> AddPaymentRequestPayInP2P(string orgId, MPaymentRequest paymentRequest, MMerchant merchant)
        {
            repository!.SetCustomOrgId(orgId); //ตรงนี้เป็น orgId ของ Merchant
            _bankAccountRepo!.SetCustomOrgId("global");
            paymentRequest.OrgId = orgId;
            paymentRequest.PayinIsPeerToPeer = true;

            var r = new MVPaymentResponse()
            {
                Status = "OK",
                Description = "Success",
            };

            //ต้องมีการ lock ในระดับ PayoutRequest ในระดับ global เลยเพื่อกัน race condition
            var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
            using var redPmrLock = await _redis.AcquireRedLockAsync(
                $"lock:AddPaymentRequestPayInP2P:{environment}",  // resource
                TimeSpan.FromSeconds(5)   // lock expiry
            );

            if (!redPmrLock.IsAcquired)
            {
                r.Status = "ERROR_UNABLE_TO_ACQUIRE_LOCK";
                r.Description = $"Unable to acquire lock 'lock:AddPaymentRequestPayInP2P:{environment}'";
                return r;
            }

            if (string.IsNullOrEmpty(paymentRequest.RefId1))
            {
                r.Status = "REF_ID1_MISSING";
                r.Description = $"Ref ID1 is missing!!!";

                return r;
            }

            if (merchant.RiskPolicyId == null || merchant.RiskPolicyId == Guid.Empty)
            {
                if (string.IsNullOrEmpty(paymentRequest.PayerName))
                {
                    r.Status = "PAYER_NAME_MISSING";
                    r.Description = $"PayerName field is missing!!!";

                    return r;
                }
            }
            else
            {
                var (policyPassed, policyReason, policyLines) = await ValidatePayInPolicy(orgId, merchant, paymentRequest);
                if (!policyPassed)
                {
                    r.Status = "REJECTED_BY_RISK_POLICY";
                    r.Description = policyReason;

                    var _ = await AddRejectedPaymentRequest(paymentRequest, r, policyLines);
                    return r;
                }
            }

            var isRefIdExist = await repository!.IsRefIdExist(paymentRequest.RefId1);
            if (isRefIdExist)
            {
                r.Status = "REF_ID1_DUPLICATE";
                r.Description = $"Ref ID1 [{paymentRequest.RefId1}] is duplicate!!!";

                return r;
            }

            if (paymentRequest.Currency != "THB")
            {
                r.Status = "CURRENCY_NOT_SUPPORT";
                r.Description = $"Currency [{paymentRequest.Currency}] not currently support, only THB is allowed.";

                return r;
            }

            if (!allowedQrProvider.Contains(paymentRequest.QrProvider))
            {
                r.Status = "BANK_PROVIDER_NOT_SUPPORT";
                r.Description = $"Provider [{paymentRequest.QrProvider}] not currently support, only [{string.Join(", ", allowedQrProvider)}] are allowed.";

                return r;
            }

            if (paymentRequest.RequestedAmount <= 0)
            {
                r.Status = "INVALID_PAYMENT_AMOUNT";
                r.Description = $"Request amount [{paymentRequest.RequestedAmount}] must be greater than 0.00";

                return r;
            }

            var currentDailyTxBalance = await GetMerchantCurrentDailyTxBalance("global", merchant);

            var txAmountLimit = merchant.PayinDailyTxAmountLimit;
            if (txAmountLimit > 0)
            {
                //จะทำการ check ถ้า set ค่า txAmountLimit ไว้มากกว่า 0
                if ((currentDailyTxBalance.TxAmount + (decimal) paymentRequest.RequestedAmount!) > txAmountLimit)
                {
                    r.Status = "ERROR_DAILY_AMOUNT_EXCEEDED";
                    r.Description = $"Merchant daily transaction amount exceeded, CurrentDailyTxAmount=[{currentDailyTxBalance.TxAmount}], RequestedAmount=[{paymentRequest.RequestedAmount}], MaxDailyAmount=[{txAmountLimit}]";
                    
                    var _ = await AddRejectedPaymentRequest(paymentRequest, r, [ r.Description ]);
                    return r;
                }
            }

            var txCountLimit = merchant.PayinDailyTxCountLimit;
            if (txCountLimit > 0)
            {
                //จะทำการ check ถ้า set ค่า txCountLimit ไว้มากกว่า 0
                if ((currentDailyTxBalance.TxCount + 1) > txCountLimit)
                {
                    r.Status = "ERROR_DAILY_COUNT_EXCEEDED";
                    r.Description = $"Merchant daily transaction count exceeded, CurrentDailyTxCount=[{currentDailyTxBalance.TxCount}], MaxDailyCount=[{txCountLimit}]";
                    
                    var _ = await AddRejectedPaymentRequest(paymentRequest, r, [ r.Description ]);
                    return r;
                }
            }

            //Validate ว่า amount เกิน range ของ merchant มั้ย
            var minAmt = merchant.PayinMinAmount;
            var maxAmt = merchant.PayinMaxAmount;
            var requestAmt = paymentRequest.RequestedAmount;

            if ((requestAmt < minAmt) || (requestAmt > maxAmt))
            {
                r.Status = "ERROR_VALUE_NOT_IN_RANGE";
                r.Description = $"Amount [{requestAmt}] not in allow range -> [{minAmt}, {maxAmt}]";

                var _ = await AddRejectedPaymentRequest(paymentRequest, r, [ r.Description ]);
                return r;
            }

            //ไม่ต้องมี logic สำหรับ random เศษสตางค์แล้ว
            var amt = paymentRequest.RequestedAmount;
            amt ??= 0;

            paymentRequest.GeneratedAmount = amt;

            //logic ตรงนี้ให้ไป alocate Payout bank account ที่เป็น pending PayOut Request 
            //บัญชีตรงของ Payout Request ต้องเป็น PromptPay ด้วย
            var (bnkAcct, payoutRequest, lines) = await GetPeer2PeerBankAccount(paymentRequest, merchant);
            if (bnkAcct == null)
            {
                r.Status = "ERROR_NO_P2P_ACCOUNT_MATCH";
                r.Description = $"No peer to peer bank account match!!!";

                var _ = await AddRejectedPaymentRequest(paymentRequest, r, lines);
                return r;
            }

            if (bnkAcct.AccountType != "PromptPay")
            {
                //ให้ mocked ไว้ก่อนเพื่อไม่ให้มันไปตายที่ CreatePaymentResponse() ตอนสร้าง QR
                bnkAcct.PromptPayId = "0000000000000";
            }

            paymentRequest.Status = "Pending";
            var pmResponse = await CreatePaymentResponse(paymentRequest, bnkAcct, merchant);
            if (pmResponse.Status != "OK")
            {
                return pmResponse;
            }

            if (bnkAcct.AccountType != "PromptPay")
            {
                //ไม่ต้องส่งออกไป เพราะว่าบัญชีที่จะรับโอนไมมี PromptPay
                pmResponse.PaymentResponse!.QrCode = "";
                pmResponse.PaymentResponse!.QrCodeImage = "";
                pmResponse.PaymentResponse!.IsQrAvailable = false;
                bnkAcct.PromptPayId = ""; //reset มันกลับเป็น blank
            }

            var existingPayout = await repository!.ProcessPartialPayoutHistory(payoutRequest!, paymentRequest, "Add");
            if (existingPayout == null)
            {
                r.Status = "ERROR_NO_PAYOUT_REQUEST_FOUND";
                r.Description = $"Unable to update partial payout history!!!";

                var _ = await AddRejectedPaymentRequest(paymentRequest, r, lines);
                return r;
            }

            var jsonString = JsonSerializer.Serialize(pmResponse.PaymentResponse);
            paymentRequest.ResponseData = jsonString;

            var messageString = JsonSerializer.Serialize(lines);
            paymentRequest.ProcessingMessages = messageString;

            //Logic สำหรับการสร้าง QR payment ตรงนี้
            paymentRequest.QrCode = pmResponse.PaymentResponse?.QrCode; //เก็บไว้ใช้ที่ payin-status page
            paymentRequest.PayinPeer2PeerPayoutId = payoutRequest?.Id.ToString(); //เอาไว้บอกว่าทำ P2P กับ payout request อันไหน
            paymentRequest.Status = "Pending";
            paymentRequest.Direction = "PayIn";
            paymentRequest.PayinBankAccountName = bnkAcct.AccountName;
            paymentRequest.PayinBankAccountNo = bnkAcct.AccountNumber;
            paymentRequest.PayinBankCode = bnkAcct.BankCode;
            paymentRequest.PayinPromptPayId = bnkAcct.PromptPayId;
            paymentRequest.PayinAccountType = bnkAcct.AccountType;
            paymentRequest.PayinAccountLevel = bnkAcct.AccountLevel;
            paymentRequest.PayInFeePct = merchant.PayinFeePct;
            paymentRequest.PayinBankAccountId = bnkAcct.Id.ToString();
            paymentRequest.FeeDeductionSource = merchant.PayInFeeWalletSource; //MerchantWallet, PointWallet - ไว้ใช้ตอนหักค่าธรรมเนียม payin

            //ต่อให้ยังไม่หักค่าธรรมเนียมจริง ๆ ตอนนี้ ก็ควรเช็คไว้ก่อนว่ามียอด balance พอหรือไม่ ถ้าหักค่าธรรมเนียมจาก Point Wallet
            if (merchant.PayInFeeWalletSource == "PointWallet")
            {
                var payinFee = Math.Round((decimal) ((paymentRequest.GeneratedAmount ?? 0) * (merchant.PayinFeePct ?? 0) / 100.0), 2, MidpointRounding.AwayFromZero);
                if (payinFee > 0)
                {
                    var merchantId = merchant.Id.ToString()!;
                    var feeWallet = await _pointService!.GetWalletByRefIdAndType(orgId, merchantId, "MerchantPoint");
                    var feeWalletBalance = feeWallet?.Wallet?.PointBalanceDecimal ?? 0;
                    if ((feeWallet!.Status != "OK") || (feeWalletBalance < payinFee))
                    {
                        r.Status = "ERROR_INSUFFICIENT_BALANCE";
                        r.Description = $"Point wallet has insufficient balance for fee, MerchantId=[{merchantId}], CurrentBalance=[{feeWalletBalance}], RequiredAmount=[{payinFee}]";

                        var _rej = await AddRejectedPaymentRequest(paymentRequest, r, lines);
                        return r;
                    }
                }
            }

            _ = await repository!.AddPaymentRequest(paymentRequest);

            TriggerPayInRequestedEvent(orgId, paymentRequest);

            return pmResponse;
        }

        public async Task<MVPaymentResponse> AddPaymentRequestPayIn(string orgId, MPaymentRequest paymentRequest, MMerchant merchant, bool checkRefIdDuplicate = true)
        {
            repository!.SetCustomOrgId(orgId); //ตรงนี้เป็น orgId ของ Merchant
            _bankAccountRepo!.SetCustomOrgId("global");
            paymentRequest.OrgId = orgId;
            paymentRequest.PayinIsPeerToPeer = false;

            var r = new MVPaymentResponse()
            {
                Status = "OK",
                Description = "Success",
            };

            if (string.IsNullOrEmpty(paymentRequest.RefId1))
            {
                r.Status = "REF_ID1_MISSING";
                r.Description = $"Ref ID1 is missing!!!";

                return r;
            }

            //เปิดตรงนี้ให้ check PayerName ด้วยนะ
            if (merchant.RiskPolicyId == null || merchant.RiskPolicyId == Guid.Empty)
            {
                if (string.IsNullOrEmpty(paymentRequest.PayerName))
                {
                    r.Status = "PAYER_NAME_MISSING";
                    r.Description = $"PayerName is missing!!!";

                    return r;
                }
            }
            else
            {
                var (policyPassed, policyReason, policyLines) = await ValidatePayInPolicy(orgId, merchant, paymentRequest);
                if (!policyPassed)
                {
                    r.Status = "REJECTED_BY_RISK_POLICY";
                    r.Description = policyReason;

                    var _ = await AddRejectedPaymentRequest(paymentRequest, r, policyLines);
                    return r;
                }
            }

            if (checkRefIdDuplicate)
            {
                var isRefIdExist = await repository!.IsRefIdExist(paymentRequest.RefId1);
                if (isRefIdExist)
                {
                    r.Status = "REF_ID1_DUPLICATE";
                    r.Description = $"Ref ID1 [{paymentRequest.RefId1}] is duplicate!!!";

                    return r;
                }
            }

            if (paymentRequest.Currency != "THB")
            {
                r.Status = "CURRENCY_NOT_SUPPORT";
                r.Description = $"Currency [{paymentRequest.Currency}] not currently support, only THB is allowed.";

                return r;
            }

            if (!allowedQrProvider.Contains(paymentRequest.QrProvider))
            {
                r.Status = "BANK_PROVIDER_NOT_SUPPORT";
                r.Description = $"Provider [{paymentRequest.QrProvider}] not currently support, only [{string.Join(", ", allowedQrProvider)}] are allowed.";

                return r;
            }

            if (paymentRequest.RequestedAmount <= 0)
            {
                r.Status = "INVALID_PAYMENT_AMOUNT";
                r.Description = $"Request amount [{paymentRequest.RequestedAmount}] must be greater than 0.00";

                return r;
            }

            var currentDailyTxBalance = await GetMerchantCurrentDailyTxBalance("global", merchant);

            var txAmountLimit = merchant.PayinDailyTxAmountLimit;
            if (txAmountLimit > 0)
            {
                //จะทำการ check ถ้า set ค่า txAmountLimit ไว้มากกว่า 0
                if ((currentDailyTxBalance.TxAmount + (decimal) paymentRequest.RequestedAmount!) > txAmountLimit)
                {
                    r.Status = "ERROR_DAILY_AMOUNT_EXCEEDED";
                    r.Description = $"Merchant daily transaction amount exceeded, CurrentDailyTxAmount=[{currentDailyTxBalance.TxAmount}], RequestedAmount=[{paymentRequest.RequestedAmount}], MaxDailyAmount=[{txAmountLimit}]";
                    
                    var _ = await AddRejectedPaymentRequest(paymentRequest, r, [ r.Description ]);
                    return r;
                }
            }

            var txCountLimit = merchant.PayinDailyTxCountLimit;
            if (txCountLimit > 0)
            {
                //จะทำการ check ถ้า set ค่า txCountLimit ไว้มากกว่า 0
                if ((currentDailyTxBalance.TxCount + 1) > txCountLimit)
                {
                    r.Status = "ERROR_DAILY_COUNT_EXCEEDED";
                    r.Description = $"Merchant daily transaction count exceeded, CurrentDailyTxCount=[{currentDailyTxBalance.TxCount}], MaxDailyCount=[{txCountLimit}]";
                    
                    var _ = await AddRejectedPaymentRequest(paymentRequest, r, [ r.Description ]);
                    return r;
                }
            }

            //Validate ว่า amount เกิน range ของ merchant มั้ย
            var minAmt = merchant.PayinMinAmount;
            var maxAmt = merchant.PayinMaxAmount;
            var requestAmt = paymentRequest.RequestedAmount;

            if ((requestAmt < minAmt) || (requestAmt > maxAmt))
            {
                r.Status = "ERROR_VALUE_NOT_IN_RANGE";
                r.Description = $"Amount [{requestAmt}] not in allow range -> [{minAmt}, {maxAmt}]";

                var _ = await AddRejectedPaymentRequest(paymentRequest, r, [ r.Description ]);
                return r;
            }

            var (bnkAcct, lines) = await GetPayInBankAccount(paymentRequest, merchant);
            if (bnkAcct == null)
            {
                r.Status = "ERROR_NO_PAYIN_ACCOUNT_MATCH";
                r.Description = $"No pay-in bank account match!!!";

                var _ = await AddRejectedPaymentRequest(paymentRequest, r, lines);
                return r;
            }

            paymentRequest.GeneratedAmount = GetGeneratedAmount(paymentRequest, merchant, bnkAcct);

            paymentRequest.Status = "Pending";
            var pmResponse = await CreatePaymentResponse(paymentRequest, bnkAcct, merchant);
            if (pmResponse.Status != "OK")
            {
                return pmResponse;
            }

            var jsonString = JsonSerializer.Serialize(pmResponse.PaymentResponse);
            paymentRequest.ResponseData = jsonString;

            var messageString = JsonSerializer.Serialize(lines);
            paymentRequest.ProcessingMessages = messageString;

            //Logic สำหรับการสร้าง QR payment ตรงนี้
            paymentRequest.QrCode = pmResponse.PaymentResponse?.QrCode; //เก็บไว้ใช้ที่ payin-status page
            paymentRequest.Status = "Pending";
            paymentRequest.Direction = "PayIn";
            paymentRequest.PayinBankAccountName = bnkAcct.AccountName;
            paymentRequest.PayinBankAccountNo = bnkAcct.AccountNumber;
            paymentRequest.PayinBankCode = bnkAcct.BankCode;
            paymentRequest.PayinPromptPayId = bnkAcct.PromptPayId;
            paymentRequest.PayinAccountType = bnkAcct.AccountType;
            paymentRequest.PayinAccountLevel = bnkAcct.AccountLevel;
            paymentRequest.PayInFeePct = merchant.PayinFeePct;
            paymentRequest.PayinBankAccountId = bnkAcct.Id.ToString();
            paymentRequest.FeeDeductionSource = merchant.PayInFeeWalletSource; //MerchantWallet, PointWallet - ไว้ใช้ตอนหักค่าธรรมเนียม payin

            //ต่อให้ยังไม่หักค่าธรรมเนียมจริง ๆ ตอนนี้ ก็ควรเช็คไว้ก่อนว่ามียอด balance พอหรือไม่ ถ้าหักค่าธรรมเนียมจาก Point Wallet
            if (merchant.PayInFeeWalletSource == "PointWallet")
            {
                var payinFee = Math.Round((decimal) ((paymentRequest.GeneratedAmount ?? 0) * (merchant.PayinFeePct ?? 0) / 100.0), 2, MidpointRounding.AwayFromZero);
                if (payinFee > 0)
                {
                    var merchantId = merchant.Id.ToString()!;
                    var feeWallet = await _pointService!.GetWalletByRefIdAndType(orgId, merchantId, "MerchantPoint");
                    var feeWalletBalance = feeWallet?.Wallet?.PointBalanceDecimal ?? 0;
                    if ((feeWallet!.Status != "OK") || (feeWalletBalance < payinFee))
                    {
                        r.Status = "ERROR_INSUFFICIENT_BALANCE";
                        r.Description = $"Point wallet has insufficient balance for fee, MerchantId=[{merchantId}], CurrentBalance=[{feeWalletBalance}], RequiredAmount=[{payinFee}]";

                        var _rej = await AddRejectedPaymentRequest(paymentRequest, r, lines);
                        return r;
                    }
                }
            }

            _ = await repository!.AddPaymentRequest(paymentRequest);

            TriggerPayInRequestedEvent(orgId, paymentRequest);

            return pmResponse;
        }

        //ดึง Risk Policy โดยพยายามอ่านจาก cache ก่อน ถ้าไม่มีค่อย fallback ไปที่ DB
        private async Task<MRiskPolicy?> GetRiskPolicyCached(string orgId, string riskPolicyId)
        {
            var cacheKey = CacheHelper.CreateRiskPolicyKey(orgId, riskPolicyId);
            var cached = await _redis.GetObjectAsync<MRiskPolicy>(cacheKey);
            if (cached != null)
            {
                return cached;
            }

            _riskPolicyRepo!.SetCustomOrgId(orgId);
            var policy = await _riskPolicyRepo!.GetRiskPolicyByIdV2(riskPolicyId);
            if (policy != null)
            {
                await _redis.SetObjectAsync(cacheKey, policy, TimeSpan.FromMinutes(30));
            }

            return policy;
        }

        //Risk Policy กับ IoC เป็น feature ระดับ admin จัดการผ่าน AdminRiskPolicyController/AdminIocController
        //ซึ่ง hardcode OrgId="global" เสมอ (ไม่ผูกกับ orgId ของ merchant แต่ละราย) เลยต้อง lookup ด้วย "global" เท่านั้น
        private const string RiskPolicyOrgScope = "global";

        //Validate pay-in request กับ Risk Policy ของ merchant (ถ้ามีการเลือกไว้) - เช็ค payer name กับ Allow*PayerName rules
        //Lines เป็น step-by-step log แบบเดียวกับ GetPeer2PeerBankAccount() เอาไว้โชว์ใน Processing Steps ช่วย debug
        private async Task<(bool Passed, string? Reason, List<string> Lines)> ValidatePayInPolicy(string orgId, MMerchant merchant, MPaymentRequest paymentRequest)
        {
            List<string> lines = [];

            if (merchant.RiskPolicyId == null || merchant.RiskPolicyId == Guid.Empty)
            {
                //ไม่มีการเลือก policy ที่ merchant ก็ไม่ต้องทำอะไร
                lines.Add("PolicyCheck0 - Merchant has no RiskPolicyId set, skip policy check");
                return (true, null, lines);
            }

            var riskPolicyId = merchant.RiskPolicyId.Value.ToString();
            lines.Add($"PolicyCheck0 - Merchant RiskPolicyId=[{riskPolicyId}], resolving policy (cache-first)...");

            var policy = await GetRiskPolicyCached(RiskPolicyOrgScope, riskPolicyId);
            if (policy == null)
            {
                //Policy ที่ merchant ผูกไว้หาไม่เจอ (อาจถูกลบไปแล้ว) ไม่ block การทำงาน
                lines.Add($"PolicyCheck1 - RiskPolicyId=[{riskPolicyId}] not found (may have been deleted), skip policy check");
                return (true, null, lines);
            }

            lines.Add($"PolicyCheck1 - Policy resolved: Name=[{policy.Name}], Status=[{policy.Status}], " +
                $"AllowBlankPayerName=[{policy.AllowBlankPayerName}], AllowUnknownPayerName=[{policy.AllowUnknownPayerName}], " +
                $"AllowSuspiciousPayerName=[{policy.AllowSuspiciousPayerName}], AllowMaliciousPayerName=[{policy.AllowMaliciousPayerName}]");

            var payerName = paymentRequest.PayerName?.Trim();
            if (string.IsNullOrEmpty(payerName))
            {
                lines.Add("PolicyCheck2 - PayerName is blank/null");
                if (!policy.AllowBlankPayerName)
                {
                    var reason = $"Payer name is blank, not allowed by risk policy [{policy.Name}]";
                    lines.Add($"PolicyCheck3 - REJECTED: {reason}");
                    return (false, reason, lines);
                }

                lines.Add("PolicyCheck3 - Policy allows blank payer name, PASSED");
                return (true, null, lines);
            }

            lines.Add($"PolicyCheck2 - PayerName=[{payerName}], looking up IoC (Type=PayerName, OrgScope=[{RiskPolicyOrgScope}])...");

            _iocRepo!.SetCustomOrgId(RiskPolicyOrgScope);
            var ioc = await _iocRepo!.GetIocByTypeAndValueV2("PayerName", payerName);
            var reputation = ioc?.Reputation;

            if (ioc == null || string.IsNullOrEmpty(reputation) || reputation == "Unknown")
            {
                //ไม่เจอ payer name ใน IoC หรือเจอแต่ reputation เป็น Unknown ก็ถือเป็น unknown
                lines.Add(ioc == null
                    ? "PolicyCheck3 - No IoC record found for this PayerName -> treated as Unknown"
                    : $"PolicyCheck3 - IoC found (IocId=[{ioc.Id}]) but Reputation=[Unknown] -> treated as Unknown");

                if (!policy.AllowUnknownPayerName)
                {
                    var reason = $"Payer name [{payerName}] is unknown (not found in IoC), not allowed by risk policy [{policy.Name}]";
                    lines.Add($"PolicyCheck4 - REJECTED: {reason}");
                    return (false, reason, lines);
                }

                lines.Add("PolicyCheck4 - Policy allows unknown payer name, PASSED");
                return (true, null, lines);
            }

            lines.Add($"PolicyCheck3 - IoC found (IocId=[{ioc!.Id}]), Reputation=[{reputation}], SeenCount=[{ioc.SeenCount}]");

            if (reputation == "Suspicious" && !policy.AllowSuspiciousPayerName)
            {
                var reason = $"Payer name [{payerName}] matches IoC with Suspicious reputation, not allowed by risk policy [{policy.Name}]";
                lines.Add($"PolicyCheck4 - REJECTED: {reason}");
                return (false, reason, lines);
            }

            if (reputation == "Malicious" && !policy.AllowMaliciousPayerName)
            {
                var reason = $"Payer name [{payerName}] matches IoC with Malicious reputation, not allowed by risk policy [{policy.Name}]";
                lines.Add($"PolicyCheck4 - REJECTED: {reason}");
                return (false, reason, lines);
            }

            lines.Add($"PolicyCheck4 - Reputation=[{reputation}] allowed by policy, PASSED");
            return (true, null, lines);
        }

        //ยิง event PayIn.Requested ไปที่ Redis stream เพื่อให้ job-dispatcher-payment.rb เอา PayerName ไป upsert เข้า IoC table
        //ยิงทุกครั้งที่มี PaymentRequest ถูกสร้างขึ้นจริง (ทั้ง accept และ reject) ตราบใดที่มี PayerName ส่งมา
        private void TriggerPayInRequestedEvent(string orgId, MPaymentRequest paymentRequest)
        {
            if (string.IsNullOrWhiteSpace(paymentRequest.PayerName))
            {
                return;
            }

            _ = _jobService!.CreatePayInRequestedJob(orgId, "PayIn.Requested", paymentRequest, true);
        }

        private async Task<MVPaymentResponse> AddRejectedPaymentRequest(MPaymentRequest paymentRequest, MVPaymentResponse r, List<string> lines)
        {
            paymentRequest.ResponseData = "{}";

            var errorMessages = JsonSerializer.Serialize(lines);
            paymentRequest.ProcessingMessages = errorMessages;

            paymentRequest.Status = "Rejected";
            paymentRequest.StatusReason = r.Description;
            paymentRequest.Direction = "PayIn";
            paymentRequest.PayinBankAccountName = "";
            paymentRequest.PayinBankAccountNo = "";
            paymentRequest.PayinBankCode = "";
            paymentRequest.PayinPromptPayId = "";
            paymentRequest.PayinAccountType = "";
            paymentRequest.PayinAccountLevel = "";
            paymentRequest.PayInFeePct = 0;
            paymentRequest.PayinBankAccountId = "";

            if (paymentRequest.GeneratedAmount == null)
            {
                //เป็นเคสที่ยังไม่มีการคำนวณยอดที่จะให้แสกนเข้ามาแต่ว่าเจอ error ซะก่อน
                paymentRequest.GeneratedAmount = paymentRequest.RequestedAmount;
            }

            //ให้สร้างเอาไว้หน่อย เพื่อให้มี record ไว้ดูย้อนหลัง
            _ = await repository!.AddPaymentRequest(paymentRequest);

            TriggerPayInRequestedEvent(paymentRequest.OrgId!, paymentRequest);

            return r;
        }

        private async Task<(MBankAccount?, MPaymentRequest?, List<string>)> GetPeer2PeerBankAccount(MPaymentRequest pr, MMerchant merchant)
        {
            //var merchantId = pr.MerchantId!;
            var partialPaidCountLimit = merchant.PayoutPartialCountLimitP2P;
            partialPaidCountLimit ??= 0;

            List<string> lines = [];

            //ถ้า PayIn เป็นของ merchant แบบ MerchantOwn ต้อง match กับ payout ของ merchant เดียวกันเท่านั้น
            var isPayInMerchantOwn = merchant.PayInBankCustodyType == "MerchantOwn";
            lines.Add($"Step0.0 - PayIn merchant [{pr.MerchantId}] custody type=[{merchant.PayInBankCustodyType ?? "PlatformOwn"}]");

            //1. อ่านค่า Payout Request ที่ pending อยู่เก็บใส่ใน list เรียงตามตัวที่เกิดก่อนขึ้นมาก่อน
            var pendingPayoutRequests = isPayInMerchantOwn
                ? await repository!.GetPendingPayOutRequests(pr.MerchantId)
                : await repository!.GetPendingPayOutRequests();

            //TODO : ให้ sorting ก่อนโดยเรียกงตามวันที่เก่าขึ้นก่อน แล้วก็ถ้าตัวไหนมี promptpay Id ก็ให้ขึ้นมาก่อนด้วย

            lines.Add($"Step0.1 - Use 1 day old 'Pending' pay-out request for selection, PayoutPartialCountLimitP2P=[{partialPaidCountLimit}]");
            lines.Add($"Step0.2 - Found [{pendingPayoutRequests.Count}] pending payout request");

            Dictionary<string, decimal?> merchantBalances = new();

            foreach (var payoutRequest in pendingPayoutRequests)
            {
                var id = payoutRequest.Id.ToString();
                var org = payoutRequest.OrgId;

                var p2pUsedAmount = payoutRequest.TotalPayOutPendingPaidAmountDecimal + payoutRequest.TotalPayOutPaidAmountDecimal;
                p2pUsedAmount ??= 0;

                var leftAmount = payoutRequest.PayOutTotalAmountDecimal - p2pUsedAmount;
                leftAmount ??= 0;

                var partialPaidCount = payoutRequest.PayoutPartialCountP2P;
                partialPaidCount ??= 0;
                
                lines.Add($"Step1.1 - ============");
                lines.Add($"Step1.2 - Request ID=[{org}:{id}], Amount=[{payoutRequest.PayOutTotalAmountDecimal}], Used=[{p2pUsedAmount}], Left=[{leftAmount}]");

                var promptPayId = payoutRequest.PayinPromptPayId;
                if (!string.IsNullOrEmpty(payoutRequest.PayinPromptPayIdOverride))
                {
                    lines.Add($"Step1.3 - Request ID=[{org}:{id}], use overrided bank account");
                    promptPayId = payoutRequest.PayinPromptPayIdOverride;
                }

                var isOverride = false;
                if (!string.IsNullOrEmpty(payoutRequest.PayinBankAccountNoOverride))
                {
                    lines.Add($"Step1.3.1 - Request ID=[{org}:{id}], use overrided bank account");
                    isOverride = true;
                }

                var accountType = "PromptPay";
                if (string.IsNullOrEmpty(promptPayId))
                {
                    lines.Add($"Step1.4 - Request ID=[{org}:{id}], PromptPay ID is empty!!!");
                    //ไม่ใช่ prompt pay
                    accountType = "Native";


                    //ให้ match ได้ด้วยถ้าไม่ใช่ promptpay
                    //continue;
                }

                var bankCode = payoutRequest.PayinBankCode;
                var bankAccountNo = payoutRequest.PayinBankAccountNo;
                var bankAccountName = payoutRequest.PayinBankAccountName;
                if (isOverride)
                {
                    bankCode = payoutRequest.PayinBankCodeOverride;
                    bankAccountNo = payoutRequest.PayinBankAccountNoOverride;
                    bankAccountName = payoutRequest.PayinBankAccountNameOverride;
                }

                var amt = (decimal?) pr.RequestedAmount!;
                amt ??= 0;

                if (leftAmount < amt)
                {
                    //ยอดไม่พอ
                    lines.Add($"Step1.4 - Request ID=[{org}:{id}], Skip because not enough amount left=[{leftAmount}], required=[{amt}]!!!");
                    continue;
                }

                if (partialPaidCountLimit > 0)
                {
                    if (partialPaidCount >= partialPaidCountLimit)
                    {
                        lines.Add($"Step1.5 - Request ID=[{org}:{id}], Skip partial paid count [{partialPaidCount}] is >= [{partialPaidCountLimit}]");
                        continue;
                    }
                }

                if (pr.PayerName == bankAccountName)
                {
                    lines.Add($"Step1.6 - Request ID=[{org}:{id}], Payer name matches bank account name, then skip");
                    continue;
                }

                if (payoutRequest.PayoutIsWithdrawal == true)
                {
                    lines.Add($"Step1.7 - Request ID=[{org}:{id}], This is a withdrawal request, then skip");
                    continue;
                }

                if (!isPayInMerchantOwn && payoutRequest.PayInBankCustodyType == "MerchantOwn")
                {
                    //PayIn เป็น PlatformOwn ห้ามหยิบ payout ของ merchant แบบ MerchantOwn มาใช้ (สงวนไว้ P2P เฉพาะ merchant เดียวกันเท่านั้น)
                    lines.Add($"Step1.7.3 - Request ID=[{org}:{id}], PayIn is PlatformOwn but payout merchant [{payoutRequest.MerchantId}] is MerchantOwn, then skip");
                    continue;
                }

                var payoutSelectionType = payoutRequest.PayoutSelectionTypeP2P;
                if (string.IsNullOrEmpty(payoutSelectionType))
                {
                    payoutSelectionType = "AllowAll"; //ถ้าไม่เลือก ถือเป็น Allow All
                }

                if (payoutSelectionType == "NotAllow")
                {
                    lines.Add($"Step1.7.1 - Request ID=[{org}:{id}], PayoutSelectionTypeP2P=[NotAllow], then skip");
                    continue;
                }

                if (payoutSelectionType == "AllowForSameMerchant")
                {
                    if (payoutRequest.MerchantId != pr.MerchantId)
                    {
                        lines.Add($"Step1.7.2 - Request ID=[{org}:{id}], PayoutSelectionTypeP2P=[AllowForSameMerchant] but merchant [{payoutRequest.MerchantId}] != payin merchant [{pr.MerchantId}], then skip");
                        continue;
                    }
                }

                //เช็คว่า merchant ของ payout นั้นมี balance เหลือพอที่จะโอนออกมั้ยถ้าไม่พอก็ skip ไปเลย, ควรจำ cache balance ของ merchant นั้นด้วย
                //เพราะว่ารอบนี้อาจจะมีหลาย payout request ของ merchant เดียวกันเข้ามาใน list ก็ได้
                var mcBalance = await GetMerchantCurrentBalance(payoutRequest, merchantBalances);
                if (mcBalance == null)
                {
                    lines.Add($"Step1.8.1 - Request ID=[{org}:{id}], Unable to get merchant current balance of merchant [{payoutRequest.OrgId}], then skip");
                    continue;
                }
                else if (mcBalance < amt)
                {
                    lines.Add($"Step1.8.2 - Request ID=[{org}:{id}], Merchant [{payoutRequest.OrgId}] current balance [{mcBalance}] is not enough for requested amount [{amt}], then skip");
                    continue;
                }

                lines.Add($"Step1.9 - Request ID=[{org}:{id}], Found bank account with PromptPay ID=[{promptPayId}], AccountName=[{bankCode}:{bankAccountName}]");
                var ba = new MBankAccount()
                {
                    BankCode = bankCode,
                    PromptPayId = promptPayId,
                    AccountNumber = bankAccountNo,
                    AccountName = bankAccountName,
                    AccountType = accountType,
                };

                return (ba, payoutRequest, lines);
            }

            lines.Add($"Step3.1 - ===============");
            lines.Add($"Step3.2 - No PayOut request available!!!");

            //ไม่มี bank account ที่ match
            return (null, null, lines);
        }

        
        private async Task<decimal?> GetMerchantCurrentBalance(MPaymentRequest pr, Dictionary<string, decimal?> merchantBalances)
        {
            var mcId = pr.MerchantId!;

            if (merchantBalances.TryGetValue(mcId, out decimal? value))
            {
                return value;
            }

            var mcWallet = await _pointService!.GetWalletByMerchantId(pr.OrgId!, mcId);
            if (mcWallet!.Status != "OK")
            {
                merchantBalances[mcId] = 0;
                return null;
            }

            var wallet = mcWallet.Wallet!;
            wallet.PointBalanceDecimal ??= 0;

            merchantBalances[mcId] = wallet.PointBalanceDecimal;

            return wallet.PointBalanceDecimal;
        }

        private async Task<(MBankAccount?, List<string>)> GetPayInBankAccount(MPaymentRequest pr, MMerchant merchant)
        {
            var merchantId = pr.MerchantId!;
            List<string> lines = [];

            //1. เลือก list ของ bank account ที่ตรงกับ QrProvider ขึ้นมา
            //2. แต่ละ bank account ให้ดูว่าเกิน condition ที่ตั้งไว้มั้ยเช่น 
            //   2.1 ยอดรวมต่อวัน
            //   2.2 เป็น bank account ของ merchant นั้นหรือไม่ ดูจากว่าเป็น global หรือ selected
            //   2.3 bank account นั้น active อยู่หรือไม่ 
            //   2.5 ดู bank account ที่ match SelectedPayInBankAccountId มั้ยถ้า SelectedPayInBankAccountId ไม่เป็น null or empty
            //       2.5.1 อันนี้ทำเพื่อให้ผู้ใช้ระบุ PayIn bank account ID เข้ามาเองเลย
            //3. เลือกตัวแรกที่เงื่อนไขผ่าน

            if (!string.IsNullOrEmpty(pr.SelectedPayInBankAccountId))
            {
                lines.Add($"Step01 - User specified bank account ID : SelectedPayInBankAccountId -> [{pr.SelectedPayInBankAccountId}]");
                //มีการระบุ Bank Account ID เข้ามาเองโดย user
                var bankAcct = await _bankAccountRepo!.GetBankAccountById(pr.SelectedPayInBankAccountId);

                //ไม่ต้องเข็ค daily limit ตรงนี้ เพราะถือว่า user ระบุเข้ามาเองแล้ว
                return (bankAcct, lines);
            }

            //QrProvider != "PP" หมายถึงชื่อธนาคารแบบ Native โดยตรง (เช่น "SCB") ใช้ค่านี้ filter ทั้ง AccountType และ BankCode ด้านล่าง
            var accountType = pr.QrProvider == "PP" ? "PromptPay" : "Native";
            lines.Add($"Step02 - Get bank account type : accountType -> [{accountType}]");

            var param = new VMBankAccount()
            {
                AccountType = accountType,
                AccountCategory = "PayIn",
                AccountLevel = "", //เอามาทั้ง global และ selected แล้วค่อยมาเลือกอีกที
            };


            var selectedBankAccounts = await _bankAccountRepo!.GetPayInBankAccountsForMerchant(merchantId);
            var dict = selectedBankAccounts.ToDictionary(g => g.BankAccountId!, g => g.AccountNumber);

            lines.Add($"Step03 - Get all PayIn bank accounts : accountType -> [{accountType}]");

            var rawBankAccounts = await _bankAccountRepo!.GetAllBankAccounts(param); //ไม่มีเรื่องการทำ paging ตรงนี้ ถ้ามี bank account เยอะค่อยว่ากันในอนาคต

            //ดึง current daily balance/count/last-payin จาก Redis มาก่อน (ห้ามดึงจาก DB ใน loop เด็ดขาด) เพื่อเอาไป sort ตาม policy ของ merchant
            var dailyTxByBankAccountId = new Dictionary<string, MTxBalance>();
            foreach (var ba in rawBankAccounts)
            {
                var baId = ba.Id.ToString()!;
                var cacheKey = CacheHelper.CreatePayInBankAccountDailyTxKey("global", baId);
                dailyTxByBankAccountId[baId] = await _redis!.GetObjectAsync<MTxBalance>(cacheKey) ?? new MTxBalance();
            }

            //ควรปรับให้เอา AccountLevel ที่เป็น Selected ขึ้นมาก่อน จากนั้น sort รองตาม bank account selection policy ของ merchant (ถ้ามี) แล้วค่อย created date
            var policy = merchant.BankAccountSelectionPolicy;
            var bankAccountsQuery = rawBankAccounts.OrderByDescending(x => x.AccountLevel);

            IOrderedEnumerable<MBankAccount> orderedBankAccounts = policy switch
            {
                "DailyBalance" => bankAccountsQuery.ThenBy(x => dailyTxByBankAccountId[x.Id.ToString()!].TxAmount),
                "DailyCount" => bankAccountsQuery.ThenBy(x => dailyTxByBankAccountId[x.Id.ToString()!].TxCount),
                "LastTimePayIn" => bankAccountsQuery.ThenBy(x => dailyTxByBankAccountId[x.Id.ToString()!].LastTxEpoch ?? 0),
                _ => bankAccountsQuery,
            };

            var bankAccounts = orderedBankAccounts
                .ThenByDescending(x => x.CreatedDate)
                .ToList();

            //TODO : อนาคตอาจจะให้ loop จาก selectedBankAccounts union กับ global bank accounts ก็ได้
            //จะดีกว่าในกรณีที่มี bank accounts เยอะ ๆ มาก ๆ ในระบบ แต่เลือกมาสำหรับ merchant นั้นไม่กี bank account
            foreach (var bankAccount in bankAccounts)
            {
                var bankAccountId = bankAccount.Id.ToString()!;
                var bankCode = bankAccount.BankCode;
                var bankAccountNo = bankAccount.AccountNumber;
                var bankAccountName = bankAccount.AccountName;
                var promptPayId = bankAccount.PromptPayId;

                if (bankAccount.Status == "Disabled")
                {
                    lines.Add($"Step03 - Skip disabled bank account : Account -> [{bankCode} - {bankAccountName}] [bankAccountNo] [{promptPayId}]");
                    continue;
                }

                if (!IsBankAccountNameWhitelisted(merchant, bankAccountName, out var whitelistReason))
                {
                    lines.Add($"Step03.1 - Skip bank account, name not in merchant whitelist ({whitelistReason}) : Account -> [{bankCode} - {bankAccountName}] [bankAccountNo] [{promptPayId}]");
                    continue;
                }

                //ถ้า provider ไม่ใช่ "PP" แสดงว่าเจาะจงธนาคารแบบ Native (เช่น "SCB") ต้องเช็ค BankCode ให้ตรงกับ QrProvider ด้วย
                //ไม่งั้น auto-select อาจไปหยิบ native bank account ของธนาคารอื่นที่ไม่รองรับ QrProvider นี้มาใช้
                if (pr.QrProvider != "PP" && bankCode != pr.QrProvider)
                {
                    lines.Add($"Step03.2 - Skip bank account, bank code not match QrProvider [{pr.QrProvider}] : Account -> [{bankCode} - {bankAccountName}] [bankAccountNo] [{promptPayId}]");
                    continue;
                }

                //ถ้า provider เป็น "PP" (PromptPay ทั่วไป) บัญชีที่จะใช้ต้องเป็นประเภท PromptPay เท่านั้น
                //ไม่งั้น auto-select อาจไปหยิบ native bank account (เช่น SCB) ที่ไม่มี PromptPay ID / ไม่ได้ config API มาใช้สร้าง QR ไม่ได้
                if (pr.QrProvider == "PP" && bankAccount.AccountType != "PromptPay")
                {
                    lines.Add($"Step03.3 - Skip bank account, not a PromptPay account for QrProvider [PP] : Account -> [{bankCode} - {bankAccountName}] [bankAccountNo] [{promptPayId}]");
                    continue;
                }

                //Here - Bank Account Status is "Active"
                if (bankAccount.AccountLevel == "Global")
                {
                    if (!merchant.IncludeGlobalBankAccount)
                    {
                        lines.Add($"Step04.0 - Skip global bank account, merchant not allowed to use global bank account : Account -> [{bankCode} - {bankAccountName}] [bankAccountNo] [{promptPayId}]");
                        continue;
                    }

                    //ให้เช็คต่อว่ายอด daily balance ของ bank account นี้เกิน limit หรือยัง ถ้าเกินก็ skip ไป
                    var ba1 = await _bankAccountRepo!.GetBankAccountById(bankAccountId);
                    var mvBa1 = await IsDailyBalanceExceeded(ba1!);
                    if (mvBa1.Status == "YES")
                    {
                        lines.Add($"Step04.1 - Skip global bank account, daily balance exceeded ({mvBa1.Description}) : Account -> [{bankCode} - {bankAccountName}] [bankAccountNo] [{promptPayId}]");
                        continue;
                    }

                    lines.Add($"Step04 - Use global bank account : Account -> [{bankCode} - {bankAccountName}] [bankAccountNo] [{promptPayId}]");
                    return (ba1, lines);
                }

                if (bankAccount.AccountLevel == "Selected")
                {
                    //ต้องดูว่า merchant นั้นได้ผูกกับ bank นี้ไว้หรือไม่
                    if (dict.ContainsKey(bankAccountId))
                    {
                        //ให้เช็คต่อว่ายอด daily balance ของ bank account นี้เกิน limit หรือยัง ถ้าเกินก็ skip ไป
                        var ba2 = await _bankAccountRepo!.GetBankAccountById(bankAccountId);
                        var mvBa2 = await IsDailyBalanceExceeded(ba2!);
                        if (mvBa2.Status == "YES")
                        {
                            lines.Add($"Step05.0 - Skip selected bank account, daily balance exceeded ({mvBa2.Description}) : Account -> [{bankCode} - {bankAccountName}] [bankAccountNo] [{promptPayId}]");
                            continue;
                        }

                        lines.Add($"Step05.1 - Use selected bank account : Account -> [{bankCode} - {bankAccountName}] [bankAccountNo] [{promptPayId}]");
                        return (ba2, lines);
                    }
                    else
                    {
                        lines.Add($"Step05.2 - Skip unselected bank account : Account -> [{bankCode} - {bankAccountName}] [bankAccountNo] [{promptPayId}]");                        
                    }
                }
            }
            
            lines.Add($"Step06 - No bank account match!!!");

            //ไม่มี bank account ที่ match
            return (null, lines);
        }

        private async Task<MVBankAccount> IsDailyBalanceExceeded(MBankAccount ba)
        {
            var result = new MVBankAccount()
            {
                Status = "NO",
                Description = "Success",
            };
            
            var dailyLimit = ba.DailyQuota;
            if (dailyLimit <= 0)
            {
                //ไม่มีการตั้งค่า daily limit เลยถือว่าไม่เกิน limit
                result.Status = "NO";
                result.Description = "No daily limit configured for bank account";
                return result;
            }

            //ให้เอา bankAccountId ไป lookup ใน Redis ว่ามี daily balance ของ bank account นี้เท่าไหร่แล้ว ถ้าเกิน limit ก็ return false
            var cacheKey = CacheHelper.CreatePayInBankAccountDailyTxKey("global", ba.Id.ToString()!);
            var cacheValue = await _redis!.GetObjectAsync<MTxBalance>(cacheKey);

            if (cacheValue == null)
            {
                result.Status = "NO";
                result.Description = "No daily balance found for bank account";
                return result;
            }

            //ตรงนี้ ยังไม่ต้องเอายอดเงินที่จะโอนมารวมกับ cacheValue.TxAmount
            if ((double) cacheValue.TxAmount >= dailyLimit)
            {
                result.Status = "YES";
                result.Description = $"Daily balance [{cacheValue.TxAmount}] exceeded, limit [{dailyLimit}]";
                return result;
            }

            return result;
        }

        //ถ้า merchant ไม่ได้กรอก whitelist ไว้เลย ก็ถือว่าใช้ได้กับทุกชื่อ bank account name
        //ถ้ากรอกไว้ ชื่อใน whitelist ต้องเป็น substring ของ bank account name ถึงจะถือว่าใช้ได้ (case-insensitive)
        private static bool IsBankAccountNameWhitelisted(MMerchant merchant, string? bankAccountName, out string reason)
        {
            var whitelist = merchant.WhitelistBankAccountNamesArr;
            if (whitelist == null || whitelist.Count == 0)
            {
                reason = "no whitelist configured for merchant, allow any account name";
                return true;
            }

            if (string.IsNullOrEmpty(bankAccountName))
            {
                reason = "bank account name is empty";
                return false;
            }

            foreach (var name in whitelist)
            {
                if (!string.IsNullOrEmpty(name) && bankAccountName.Contains(name, StringComparison.OrdinalIgnoreCase))
                {
                    reason = $"matched whitelist entry [{name}]";
                    return true;
                }
            }

            reason = "no whitelist entry matched";
            return false;
        }

        private async Task<MVPaymentResponse> CreatePaymentResponse(MPaymentRequest pr, MBankAccount bnkAcct, MMerchant mc)
        {
            var mvResponse = new MVPaymentResponse()
            {
                Status = "OK",
                Description = "Success",    
            };

            IQrGenerator qrGenerator;
            QrGeneratorResult? qrResult = null;

            if (pr.QrProvider == "PP")
            {
                qrGenerator = new QrGeneratorPromptPay(pr, bnkAcct);
                qrResult = qrGenerator.Generate();
            }
            else if (pr.QrProvider == "SCB")
            {
                qrGenerator = new QrGeneratorSCB(pr, bnkAcct, _redis);
                qrResult = await qrGenerator.GenerateAsync();
            }

            if (qrResult == null)
            {
                mvResponse.Status = "INVALID_QR_PROVIDER";
                mvResponse.Description = $"Invalid QR provider [{pr.QrProvider}]";
                return mvResponse;
            }
            else if (qrResult.Status != "OK")
            {
                //ส่ง error จริง ๆ ที่เกิดขึ้นเพื่อส่งออกไปด้วย เช่น ปัญหาจากการเรียก API ของธนาคาร
                mvResponse.Status = qrResult.Status;
                mvResponse.Description = qrResult.Description;
                return mvResponse;
            }

            //ให้ set expire minute ได้ใน level ของ merchant ด้วย แต่ตอนนี้ให้ default เป็น 30 นาที
            var expireMinute = mc.PayinExpireMinute;
            if ((expireMinute == null) || (expireMinute <= 0))
            {
                expireMinute = 30;
            }

            pr.ExpireDate = DateTime.UtcNow.AddMinutes((double) expireMinute); //Payment Request จะหมดอายุใน XX นาที
            var pmr = new MPaymentResponse
            {
                CreatedAt = pr.CreatedDate,
                ExpireAt = pr.ExpireDate,

                Id = pr.Id.ToString(),
                ReferenceId = pr.RefId1,
                RefId1 = pr.RefId1,
                RefId2 = pr.RefId2,
                RefId3 = pr.RefId3,
                SessionId = pr.Id.ToString(),
                WebsocketPath = "/realtime/payment-tx",
                Type = pr.Direction,
                Status = pr.Status,
                RequestedAmount = pr.RequestedAmount,
                GeneratedAmount = pr.GeneratedAmount, //ตรงนี้ต้อง random ทศนิยม
                Currency = pr.Currency,
                QrCodeImage = qrResult.Base64Image,
                QrCode = qrResult.QrPayload,

                PayInBankAccountName = bnkAcct.AccountName,
                PayInBankAccountNo = bnkAcct.AccountNumber,
                PayInBankCode = bnkAcct.BankCode,
                PayInPromptPayId = bnkAcct.PromptPayId,
                IsQrAvailable = false
            };

            if (!string.IsNullOrEmpty(pmr.PayInPromptPayId))
            {
                pmr.IsQrAvailable = true;
            }

            // สร้าง token สำหรับ upload slip แล้วเก็บใน Redis 1 วัน
            var slipToken = Guid.NewGuid().ToString();
            var slipCacheKey = CacheHelper.CreatePayInSlipUploadTokenKey(pr.OrgId!);
            _ = _redis.SetObjectAsync($"{slipCacheKey}:{pr.Id}:{slipToken}", pr.Id!.ToString(), TimeSpan.FromMinutes(60 * 24));
            pmr.SlipUploadUrl = $"/payin-slip-upload/{pr.OrgId}/{pr.Id}/{slipToken}";

            // สร้าง token สำหรับดู payment status แล้วเก็บใน Redis 1 วัน (แยกจาก slip token)
            var statusToken = Guid.NewGuid().ToString();
            var statusCacheKey = CacheHelper.CreatePayInStatusTokenKey(pr.OrgId!);
            _ = _redis.SetObjectAsync($"{statusCacheKey}:{pr.Id}:{statusToken}", pr.Id!.ToString(), TimeSpan.FromMinutes(60 * 24));
            pmr.PaymentStatusUrl = $"/payin-status/{pr.OrgId}/{pr.Id}/{statusToken}";

            mvResponse.PaymentResponse = pmr;

            return mvResponse;
        }

        public async Task<MVBase> VerifyPayInSlipToken(string paymentRequestId, string token)
        {
            var r = new MVBase() { Status = "OK", Description = "Token is valid" };

            if (!ServiceUtils.IsGuidValid(paymentRequestId))
            {
                r.Status = "UUID_INVALID";
                r.Description = $"Payment Request ID [{paymentRequestId}] format is invalid";
                return r;
            }

            // AllowAnonymous endpoint — no JWT so orgId defaults to reserved value; bypass org filter
            repository!.SetCustomOrgId("global");
            var pr = await repository!.GetPaymentRequestById(paymentRequestId);
            if (pr == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Payment Request ID [{paymentRequestId}] not found";
                return r;
            }

            var cacheKey = CacheHelper.CreatePayInSlipUploadTokenKey(pr.OrgId!);
            var cached = await _redis.GetObjectAsync<string>($"{cacheKey}:{paymentRequestId}:{token}");
            if (cached == null)
            {
                r.Status = "TOKEN_INVALID";
                r.Description = "Token is invalid or expired";
            }

            return r;
        }

        public async Task<MVBase> UploadPayInSlipById(string paymentRequestId, string token, string base64Image, string? first4 = null, string? last4 = null, string? note = null)
        {
            var verify = await VerifyPayInSlipToken(paymentRequestId, token);
            if (verify.Status != "OK") return verify;

            var pr = await repository!.GetPaymentRequestById(paymentRequestId);
            if (pr == null)
                return new MVBase { Status = "NOTFOUND", Description = $"Payment Request ID [{paymentRequestId}] not found" };

            List<MPayInSlipItem> slips;
            try
            {
                slips = string.IsNullOrEmpty(pr.PayInSlipUploads)
                    ? []
                    : JsonSerializer.Deserialize<List<MPayInSlipItem>>(pr.PayInSlipUploads) ?? [];
            }
            catch { slips = []; }

            slips.Add(new MPayInSlipItem { SlipId = Guid.NewGuid().ToString(), ImageBase64 = base64Image, UploadedAt = DateTime.UtcNow, First4 = first4, Last4 = last4, Note = note });

            var slipsJson = JsonSerializer.Serialize(slips);
            await repository!.UpdatePayInSlipById(paymentRequestId, slipsJson, slips.Count);

            if (!string.IsNullOrEmpty(first4) && !string.IsNullOrEmpty(last4))
            {
                var dupRecord = new MDuplicateRecord
                {
                    DupType = "PayinSlipId",
                    First4 = first4.ToUpper(),
                    Last4 = last4.ToUpper(),
                    OrgId = pr.OrgId,
                    DocumentId = paymentRequestId,
                };
                context!.DuplicateRecords!.Add(dupRecord);
                await context.SaveChangesAsync();
            }

            return new MVBase { Status = "OK", Description = "Slip uploaded successfully" };
        }

        public List<MDuplicateRecord> CheckPayInSlipDup(string first4, string last4, string? excludeDocumentId = null)
        {
            var f4 = first4.ToUpper();
            var l4 = last4.ToUpper();
            var query = context!.DuplicateRecords!
                .Where(r => r.DupType == "PayinSlipId" && r.First4 == f4 && r.Last4 == l4);
            if (!string.IsNullOrEmpty(excludeDocumentId))
                query = query.Where(r => r.DocumentId != excludeDocumentId);
            return [.. query];
        }

        public async Task<MVPayInSlipUploads> GetPayInSlipUploads(string orgId, string paymentRequestId)
        {
            var r = new MVPayInSlipUploads() { Status = "OK", Description = "Success" };

            if (!ServiceUtils.IsGuidValid(paymentRequestId))
            {
                r.Status = "UUID_INVALID";
                r.Description = $"Payment Request ID [{paymentRequestId}] format is invalid";
                return r;
            }

            repository!.SetCustomOrgId(orgId);
            var pr = await repository!.GetPaymentRequestById(paymentRequestId);
            if (pr == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Payment Request ID [{paymentRequestId}] not found";
                return r;
            }

            if (orgId != "global" && pr.OrgId != orgId)
            {
                r.Status = "ERROR_DATA_NOT_OWN_BY_ORG_ID";
                r.Description = $"Payment Request ID [{paymentRequestId}] not owned by org [{orgId}]";
                return r;
            }

            List<MPayInSlipItem> slips;
            try
            {
                slips = string.IsNullOrEmpty(pr.PayInSlipUploads)
                    ? []
                    : JsonSerializer.Deserialize<List<MPayInSlipItem>>(pr.PayInSlipUploads) ?? [];
            }
            catch { slips = []; }

            // อันที่ upload ล่าสุดอยู่บนสุด
            slips.Reverse();
            r.Slips = slips;

            return r;
        }

        public async Task<MVBase> GeneratePayInSlipUploadToken(string orgId, string paymentRequestId)
        {
            var r = new MVBase() { Status = "OK" };

            if (!ServiceUtils.IsGuidValid(paymentRequestId))
            {
                r.Status = "UUID_INVALID";
                r.Description = $"Payment Request ID [{paymentRequestId}] format is invalid";
                return r;
            }

            repository!.SetCustomOrgId(orgId);
            var pr = await repository!.GetPaymentRequestById(paymentRequestId);
            if (pr == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Payment Request ID [{paymentRequestId}] not found";
                return r;
            }

            var slipToken = Guid.NewGuid().ToString();
            var cacheKey = CacheHelper.CreatePayInSlipUploadTokenKey(pr.OrgId!);
            _ = _redis.SetObjectAsync($"{cacheKey}:{paymentRequestId}:{slipToken}", paymentRequestId, TimeSpan.FromMinutes(60 * 24));

            r.Description = "Success";
            r.SlipUploadUrl = $"/payin-slip-upload/{pr.OrgId}/{paymentRequestId}/{slipToken}";
            return r;
        }

        public async Task<MVBase> GeneratePayInStatusToken(string orgId, string paymentRequestId)
        {
            var r = new MVBase() { Status = "OK" };

            if (!ServiceUtils.IsGuidValid(paymentRequestId))
            {
                r.Status = "UUID_INVALID";
                r.Description = $"Payment Request ID [{paymentRequestId}] format is invalid";
                return r;
            }

            repository!.SetCustomOrgId(orgId);
            var pr = await repository!.GetPaymentRequestById(paymentRequestId);
            if (pr == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Payment Request ID [{paymentRequestId}] not found";
                return r;
            }

            var statusToken = Guid.NewGuid().ToString();
            var cacheKey = CacheHelper.CreatePayInStatusTokenKey(pr.OrgId!);
            _ = _redis.SetObjectAsync($"{cacheKey}:{paymentRequestId}:{statusToken}", paymentRequestId, TimeSpan.FromMinutes(60 * 24));

            r.Description = "Success";
            r.PaymentStatusUrl = $"/payin-status/{pr.OrgId}/{paymentRequestId}/{statusToken}";
            return r;
        }

        // Shared by GetPayInStatusByToken (status link) and GetPayInInfoBySlipToken (slip-upload
        // link) — both are no-auth, token-gated reads of the same payment request, they just
        // validate against different Redis token namespaces. QrCode here is the SAME payload
        // persisted on the payment request at creation time — never re-generated, per spec
        // ("เอา QR ของ request เดิมนั้นแหละ").
        private async Task<MVPaymentStatus> BuildPaymentStatus(MPaymentRequest pr, bool issueFreshSlipToken)
        {
            var r = new MVPaymentStatus() { Status = "OK", Description = "Success" };

            var mc = await context!.Merchants!.FirstOrDefaultAsync(m => m.Id == pr.MerchantId2);
            var merchantName = mc?.Name;

            // fallback ไป ResponseData สำหรับ record เก่าที่ยังไม่มี pr.QrCode
            var qrCode = pr.QrCode;
            if (string.IsNullOrEmpty(qrCode) && !string.IsNullOrEmpty(pr.ResponseData))
            {
                try
                {
                    qrCode = JsonSerializer.Deserialize<MPaymentResponse>(pr.ResponseData)?.QrCode;
                }
                catch { }
            }

            var slipUrl = $"/payin-slip-upload/{pr.OrgId}/{pr.Id}";
            if (issueFreshSlipToken)
            {
                // ออก slip token ใหม่สำหรับปุ่ม "Upload Slip" ในหน้า status
                var slipToken = Guid.NewGuid().ToString();
                var slipCacheKey = CacheHelper.CreatePayInSlipUploadTokenKey(pr.OrgId!);
                _ = _redis.SetObjectAsync($"{slipCacheKey}:{pr.Id}:{slipToken}", pr.Id!.ToString(), TimeSpan.FromMinutes(60 * 24));
                slipUrl = $"{slipUrl}/{slipToken}";
            }

            r.PaymentRequestId = pr.Id.ToString();
            r.PaymentStatus = pr.Status;
            r.RefId1 = pr.RefId1;
            r.RefId2 = pr.RefId2;
            r.RefId3 = pr.RefId3;
            r.PayerName = pr.PayerName;
            r.Amount = pr.GeneratedAmount ?? pr.RequestedAmount;
            r.Currency = pr.Currency;
            r.CreatedAt = pr.CreatedDate;
            r.ExpireAt = pr.ExpireDate;
            r.QrCode = qrCode;
            r.IsQrAvailable = !string.IsNullOrEmpty(qrCode);
            r.PayInBankAccountName = pr.PayinBankAccountName;
            r.PayInBankAccountNo = pr.PayinBankAccountNo;
            r.PayInBankCode = pr.PayinBankCode;
            r.PayInPromptPayId = pr.PayinPromptPayId;
            r.MerchantName = merchantName;
            r.SlipUploadUrl = issueFreshSlipToken ? slipUrl : null;

            // ปรับแก้ ข้อ 7 : ดึงรูปสลิปล่าสุดที่ upload มาแสดงด้วย ถ้ายังไม่มี upload ก็ปล่อยเป็น null
            if (!string.IsNullOrEmpty(pr.PayInSlipUploads))
            {
                try
                {
                    var slips = JsonSerializer.Deserialize<List<MPayInSlipItem>>(pr.PayInSlipUploads);
                    r.LatestSlipImageBase64 = slips != null && slips.Count > 0 ? slips[^1].ImageBase64 : null;
                }
                catch { }
            }

            return r;
        }

        // No-auth endpoint behind the PaymentStatusUrl link — page re-calls this on refresh
        // (no SignalR, per spec).
        public async Task<MVPaymentStatus> GetPayInStatusByToken(string paymentRequestId, string token)
        {
            var r = new MVPaymentStatus() { Status = "OK" };

            if (!ServiceUtils.IsGuidValid(paymentRequestId))
            {
                r.Status = "UUID_INVALID";
                r.Description = $"Payment Request ID [{paymentRequestId}] format is invalid";
                return r;
            }

            // AllowAnonymous endpoint — no JWT so orgId defaults to reserved value; bypass org filter
            repository!.SetCustomOrgId("global");
            var pr = await repository!.GetPaymentRequestById(paymentRequestId);
            if (pr == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Payment Request ID [{paymentRequestId}] not found";
                return r;
            }

            var cacheKey = CacheHelper.CreatePayInStatusTokenKey(pr.OrgId!);
            var cached = await _redis.GetObjectAsync<string>($"{cacheKey}:{paymentRequestId}:{token}");
            if (cached == null)
            {
                r.Status = "TOKEN_INVALID";
                r.Description = "Token is invalid or expired";
                return r;
            }

            return await BuildPaymentStatus(pr, issueFreshSlipToken: true);
        }

        // No-auth endpoint behind the SlipUploadUrl link — lets the slip-upload page show
        // merchant/amount/payer context so whoever uploads the slip can confirm they're
        // uploading to the right place (item 6 of the spec). Validates against the SAME slip
        // token already in the URL, no new token issued.
        public async Task<MVPaymentStatus> GetPayInInfoBySlipToken(string paymentRequestId, string token)
        {
            var r = new MVPaymentStatus() { Status = "OK" };

            if (!ServiceUtils.IsGuidValid(paymentRequestId))
            {
                r.Status = "UUID_INVALID";
                r.Description = $"Payment Request ID [{paymentRequestId}] format is invalid";
                return r;
            }

            repository!.SetCustomOrgId("global");
            var pr = await repository!.GetPaymentRequestById(paymentRequestId);
            if (pr == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Payment Request ID [{paymentRequestId}] not found";
                return r;
            }

            var cacheKey = CacheHelper.CreatePayInSlipUploadTokenKey(pr.OrgId!);
            var cached = await _redis.GetObjectAsync<string>($"{cacheKey}:{paymentRequestId}:{token}");
            if (cached == null)
            {
                r.Status = "TOKEN_INVALID";
                r.Description = "Token is invalid or expired";
                return r;
            }

            return await BuildPaymentStatus(pr, issueFreshSlipToken: false);
        }

        public async Task<MVBase> VerifyPayOutSlipToken(string paymentRequestId, string token)
        {
            var r = new MVBase() { Status = "OK", Description = "Token is valid" };

            if (!ServiceUtils.IsGuidValid(paymentRequestId))
            {
                r.Status = "UUID_INVALID";
                r.Description = $"Payment Request ID [{paymentRequestId}] format is invalid";
                return r;
            }

            repository!.SetCustomOrgId("global");
            var pr = await repository!.GetPaymentRequestById(paymentRequestId);
            if (pr == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Payment Request ID [{paymentRequestId}] not found";
                return r;
            }

            var cacheKey = CacheHelper.CreatePayOutSlipUploadTokenKey(pr.OrgId!);
            var cached = await _redis.GetObjectAsync<string>($"{cacheKey}:{paymentRequestId}:{token}");
            if (cached == null)
            {
                r.Status = "TOKEN_INVALID";
                r.Description = "Token is invalid or expired";
            }

            return r;
        }

        public async Task<MVBase> UploadPayOutSlipById(string paymentRequestId, string token, string base64Image, string? first4 = null, string? last4 = null, string? note = null)
        {
            var verify = await VerifyPayOutSlipToken(paymentRequestId, token);
            if (verify.Status != "OK") return verify;

            var pr = await repository!.GetPaymentRequestById(paymentRequestId);
            if (pr == null)
                return new MVBase { Status = "NOTFOUND", Description = $"Payment Request ID [{paymentRequestId}] not found" };

            List<MPayOutSlipItem> slips;
            try
            {
                slips = string.IsNullOrEmpty(pr.PayOutSlipUploads)
                    ? []
                    : JsonSerializer.Deserialize<List<MPayOutSlipItem>>(pr.PayOutSlipUploads) ?? [];
            }
            catch { slips = []; }

            slips.Add(new MPayOutSlipItem { SlipId = Guid.NewGuid().ToString(), ImageBase64 = base64Image, UploadedAt = DateTime.UtcNow, First4 = first4, Last4 = last4, Note = note });

            var slipsJson = JsonSerializer.Serialize(slips);
            await repository!.UpdatePayOutSlipById(paymentRequestId, slipsJson, slips.Count);

            if (!string.IsNullOrEmpty(first4) && !string.IsNullOrEmpty(last4))
            {
                var dupRecord = new MDuplicateRecord
                {
                    DupType = "PayoutSlipId",
                    First4 = first4.ToUpper(),
                    Last4 = last4.ToUpper(),
                    OrgId = pr.OrgId,
                    DocumentId = paymentRequestId,
                };
                context!.DuplicateRecords!.Add(dupRecord);
                await context.SaveChangesAsync();
            }

            return new MVBase { Status = "OK", Description = "Slip uploaded successfully" };
        }

        public List<MDuplicateRecord> CheckPayOutSlipDup(string first4, string last4, string? excludeDocumentId = null)
        {
            var f4 = first4.ToUpper();
            var l4 = last4.ToUpper();
            var query = context!.DuplicateRecords!
                .Where(r => r.DupType == "PayoutSlipId" && r.First4 == f4 && r.Last4 == l4);
            if (!string.IsNullOrEmpty(excludeDocumentId))
                query = query.Where(r => r.DocumentId != excludeDocumentId);
            return [.. query];
        }

        public async Task<MVBase> UpdatePayInSlipFirst4Last4(string orgId, string paymentRequestId, string slipId, string? first4, string? last4, string? note)
        {
            repository!.SetCustomOrgId(orgId);
            var pr = await repository!.GetPaymentRequestById(paymentRequestId);
            if (pr == null) return new MVBase { Status = "NOTFOUND", Description = "Payment request not found" };

            List<MPayInSlipItem> slips;
            try { slips = string.IsNullOrEmpty(pr.PayInSlipUploads) ? [] : JsonSerializer.Deserialize<List<MPayInSlipItem>>(pr.PayInSlipUploads) ?? []; }
            catch { slips = []; }

            var slip = slips.FirstOrDefault(s => s.SlipId == slipId);
            if (slip == null) return new MVBase { Status = "SLIP_NOT_FOUND", Description = "Slip not found by SlipId" };

            var oldFirst4 = slip.First4;
            var oldLast4 = slip.Last4;

            slip.First4 = first4;
            slip.Last4 = last4;
            slip.Note = note;
            await repository!.UpdatePayInSlipById(paymentRequestId, JsonSerializer.Serialize(slips), slips.Count);

            await SyncDuplicateRecord("PayinSlipId", pr.OrgId, paymentRequestId, oldFirst4, oldLast4, first4, last4);

            return new MVBase { Status = "OK", Description = "Updated" };
        }

        // อัพเดต DuplicateRecords ให้ตรงกับ first4/last4 ที่แก้ไขใหม่ ไม่งั้นการเช็ค dup ครั้งต่อไปจะยังอ้างอิงค่าเดิมที่ผิดอยู่
        private async Task SyncDuplicateRecord(string dupType, string? orgId, string documentId, string? oldFirst4, string? oldLast4, string? newFirst4, string? newLast4)
        {
            var oldF4 = oldFirst4?.ToUpper();
            var oldL4 = oldLast4?.ToUpper();
            var newF4 = newFirst4?.ToUpper();
            var newL4 = newLast4?.ToUpper();

            var existing = !string.IsNullOrEmpty(oldF4) && !string.IsNullOrEmpty(oldL4)
                ? await context!.DuplicateRecords!
                    .FirstOrDefaultAsync(r => r.DupType == dupType && r.DocumentId == documentId && r.First4 == oldF4 && r.Last4 == oldL4)
                : null;

            if (existing != null)
            {
                if (string.IsNullOrEmpty(newF4) || string.IsNullOrEmpty(newL4))
                {
                    context!.DuplicateRecords!.Remove(existing);
                }
                else
                {
                    existing.First4 = newF4;
                    existing.Last4 = newL4;
                }
                await context!.SaveChangesAsync();
            }
            else if (!string.IsNullOrEmpty(newF4) && !string.IsNullOrEmpty(newL4))
            {
                context!.DuplicateRecords!.Add(new MDuplicateRecord
                {
                    DupType = dupType,
                    First4 = newF4,
                    Last4 = newL4,
                    OrgId = orgId,
                    DocumentId = documentId,
                });
                await context!.SaveChangesAsync();
            }
        }

        public async Task<MVBase> UpdatePayOutSlipFirst4Last4(string orgId, string paymentRequestId, string slipId, string? first4, string? last4, string? note)
        {
            repository!.SetCustomOrgId(orgId);
            var pr = await repository!.GetPaymentRequestById(paymentRequestId);
            if (pr == null) return new MVBase { Status = "NOTFOUND", Description = "Payment request not found" };

            List<MPayOutSlipItem> slips;
            try { slips = string.IsNullOrEmpty(pr.PayOutSlipUploads) ? [] : JsonSerializer.Deserialize<List<MPayOutSlipItem>>(pr.PayOutSlipUploads) ?? []; }
            catch { slips = []; }

            var slip = slips.FirstOrDefault(s => s.SlipId == slipId);
            if (slip == null) return new MVBase { Status = "SLIP_NOT_FOUND", Description = "Slip not found by SlipId" };

            var oldFirst4 = slip.First4;
            var oldLast4 = slip.Last4;

            slip.First4 = first4;
            slip.Last4 = last4;
            slip.Note = note;
            await repository!.UpdatePayOutSlipById(paymentRequestId, JsonSerializer.Serialize(slips), slips.Count);

            await SyncDuplicateRecord("PayoutSlipId", pr.OrgId, paymentRequestId, oldFirst4, oldLast4, first4, last4);

            return new MVBase { Status = "OK", Description = "Updated" };
        }

        public async Task<MVPayOutSlipUploads> GetPayOutSlipUploads(string orgId, string paymentRequestId)
        {
            var r = new MVPayOutSlipUploads() { Status = "OK", Description = "Success" };

            if (!ServiceUtils.IsGuidValid(paymentRequestId))
            {
                r.Status = "UUID_INVALID";
                r.Description = $"Payment Request ID [{paymentRequestId}] format is invalid";
                return r;
            }

            repository!.SetCustomOrgId(orgId);
            var pr = await repository!.GetPaymentRequestById(paymentRequestId);
            if (pr == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Payment Request ID [{paymentRequestId}] not found";
                return r;
            }

            if (orgId != "global" && pr.OrgId != orgId)
            {
                r.Status = "ERROR_DATA_NOT_OWN_BY_ORG_ID";
                r.Description = $"Payment Request ID [{paymentRequestId}] not owned by org [{orgId}]";
                return r;
            }

            List<MPayOutSlipItem> slips;
            try
            {
                slips = string.IsNullOrEmpty(pr.PayOutSlipUploads)
                    ? []
                    : JsonSerializer.Deserialize<List<MPayOutSlipItem>>(pr.PayOutSlipUploads) ?? [];
            }
            catch { slips = []; }

            slips.Reverse();
            r.Slips = slips;

            return r;
        }

        public async Task<MVBase> GeneratePayOutSlipUploadToken(string orgId, string paymentRequestId)
        {
            var r = new MVBase() { Status = "OK" };

            if (!ServiceUtils.IsGuidValid(paymentRequestId))
            {
                r.Status = "UUID_INVALID";
                r.Description = $"Payment Request ID [{paymentRequestId}] format is invalid";
                return r;
            }

            repository!.SetCustomOrgId(orgId);
            var pr = await repository!.GetPaymentRequestById(paymentRequestId);
            if (pr == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Payment Request ID [{paymentRequestId}] not found";
                return r;
            }

            var slipToken = Guid.NewGuid().ToString();
            var cacheKey = CacheHelper.CreatePayOutSlipUploadTokenKey(pr.OrgId!);
            _ = _redis.SetObjectAsync($"{cacheKey}:{paymentRequestId}:{slipToken}", paymentRequestId, TimeSpan.FromMinutes(60 * 24));

            r.Description = "Success";
            r.SlipUploadUrl = $"/payout-slip-upload/{pr.OrgId}/{paymentRequestId}/{slipToken}";
            return r;
        }

        public async Task<List<MPaymentRequest>> GetPaymentRequests(string orgId, VMPaymentRequest param)
        {
            repository!.SetCustomOrgId(orgId);
            var result = await repository!.GetPaymentRequests(param);

            // ลบ ResponseData ออกเพื่อลด payload
            result.ForEach(p =>
            {
                p.ResponseData = "";
                p.ProcessingMessages = "";
                p.PartialPayoutHistory = "";
                p.PayInSlipUploads = null; // ข้อมูลใหญ่ ไม่ดึงใน list
                p.PayOutSlipUploads = null;
            });

            // ถ้าไม่ใช่ global ให้เหลือเฉพาะรายการของ orgId นั้น
            if (orgId != "global")
            {
                //ป้องกันความผิดพลาดไม่ให้ payment request ของ org หนึ่งไปโผล่ในอีก org หนึ่ง
                result.RemoveAll(p => p.OrgId != orgId);
            }

            return result;
        }

        public async Task<int> GetPaymentRequestCount(string orgId, VMPaymentRequest param)
        {
            repository!.SetCustomOrgId(orgId);
            var result = await repository!.GetPaymentRequestCount(param);

            return result;
        }

        public async Task<MVPaymentRequest> UpdatePaymentRequestById(string orgId, string paymentRequestId, MPaymentRequest paymentRequest)
        {
            repository!.SetCustomOrgId(orgId);

            var r = new MVPaymentRequest()
            {
                Status = "OK",
                Description = "Success"
            };

            if (!ServiceUtils.IsGuidValid(paymentRequestId))
            {
                r.Status = "UUID_INVALID";
                r.Description = $"Payment Request ID [{paymentRequestId}] format is invalid";

                return r;
            }

            var result = await repository!.UpdatePaymentRequestById(paymentRequestId, paymentRequest);
            if (result == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Payment Request ID [{paymentRequestId}] not found for the organization [{orgId}]";

                return r;
            }

            r.PaymentRequest = result;

            return r;
        }

        public async Task<MVPaymentRequest> DeletePayOutRequestById(string orgId, string paymentRequestId)
        {
            repository!.SetCustomOrgId(orgId);

            var r = new MVPaymentRequest()
            {
                Status = "OK",
                Description = "Success",
            };

            var existing = await repository!.GetPaymentRequestById(paymentRequestId);
            if (existing == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Payment Request ID [{paymentRequestId}] not found";
                return r;
            }

            if (existing.Status?.ToLower() != "pending")
            {
                r.Status = "INVALID_STATUS";
                r.Description = "Only Pending requests can be deleted";
                return r;
            }

            await repository!.DeletePayOutRequestById(paymentRequestId);
            return r;
        }


        public async Task<MVPaymentRequest> RejectPendingPayInRequestById(string orgId, string paymentRequestId, MPaymentRequest pmr)
        {
            repository!.SetCustomOrgId(orgId);

            var r = new MVPaymentRequest()
            {
                Status = "OK",
                Description = "Success"
            };

            var existingPmr = await GetPaymentRequestById(orgId, paymentRequestId);
            if (existingPmr.Status != "OK")
            {
                return existingPmr;
            }

            var pmt1 = existingPmr.PaymentRequest!;
            if (pmt1.Status != "Pending")
            {
                r.Status = "ERROR_PAYMENT_REQUEST_NOT_PENDING";
                r.Description = $"Payment Request ID [{paymentRequestId}] is not Pending, current status=[{pmr.Status}]";

                return r;
            }

            //ถ้าเป็น P2P ก็จะต้องยกเลิก partial pending payment ตรงนั้นไปด้วย
            if ((pmt1.PayinIsPeerToPeer == true) && !string.IsNullOrEmpty(pmt1.PayinPeer2PeerPayoutId))
            {
                var payoutRequest = await repository!.GetPaymentRequestById(pmt1.PayinPeer2PeerPayoutId);
                if (payoutRequest == null)
                {
                    r.Status = "ERROR_P2P_PAYMENT_REQUEST_NOT_FOUND";
                    r.Description = $"No P2P Pay-Out for this Payment Request ID [{paymentRequestId}]";

                    return r;
                }

                var existingPayout = await repository!.ProcessPartialPayoutHistory(payoutRequest!, pmt1, "Cancel");
                if (existingPayout == null)
                {
                    r.Status = "ERROR_P2P_PAYMENT_REQUEST_UPDATE";
                    r.Description = $"Unable to update P2P Pay-Out for this Payment Request ID [{paymentRequestId}]";

                    return r;
                }
            }

            pmr.Status = "Rejected";

            pmt1.Status = pmr.Status;
            pmt1.StatusCode = pmr.StatusCode;
            pmt1.StatusReason = pmr.StatusReason;
            pmt1.StatusCode = pmr.StatusCode;

            //สร้าง job ได้ jobId มาก็เอาไป update ใน PaymentRequest record ได้เลย
            var jobType = "PaymentIn.Rejected";
            var pmtRejectedJob = _jobService!.CreatePayInRejectedJob(pmt1.OrgId!, jobType, pmt1);
            pmr.JobId = pmtRejectedJob?.Id.ToString();

            //ยิง PaymentIn.Rejected event
            var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
            var stream = $"JobSubmitted:{environment}:{jobType}";
            var message = JsonSerializer.Serialize(pmtRejectedJob);
            var _ = await _redis.PublishMessageAsync(stream!, message);


            var pmt2 = await repository!.RejectPaymentRequestById(paymentRequestId, pmr);

            r.PaymentRequest = pmt2;
            return r;
        }

    }
}
