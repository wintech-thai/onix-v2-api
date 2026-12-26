using Its.Onix.Api.Models;
using Its.Onix.Api.Database.Repositories;
using Its.Onix.Api.ViewsModels;
using Its.Onix.Api.ModelsViews;
using Its.Onix.Api.Utils;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;

namespace Its.Onix.Api.Services
{
    public class PaymentTransactionService : BaseService, IPaymentTransactionService
    {
        private readonly IPaymentTransactionRepository? repository = null;
        private readonly IPaymentRequestRepository? _paymentRequestRepo = null;
        //private readonly IPaymentRequestService? _paymentRequestSvc = null;
        private readonly IBankAccountRepository? _bankAccountRepo = null;
        private readonly IPointService? _pointService = null;
        private readonly IJobService? _jobService = null;
        private readonly IMerchantService? _merchantService = null;
        private readonly IAccountDocService? _accountDocService = null;
        private readonly IRedisHelper _redis;
        private readonly IHubContext<PaymentHub> _hub;

        public PaymentTransactionService(
            IPaymentTransactionRepository repo,
            IPaymentRequestRepository paymentRequestRepo,
            //IPaymentRequestService paymentRequestService,
            IPointService pointService,
            IBankAccountRepository bankAccountRepo,
            IJobService jobService,
            IMerchantService merchantService,
            IAccountDocService accountDocService,
            IHubContext<PaymentHub> hub,
            IRedisHelper redis) : base()
        {
            repository = repo;
            _paymentRequestRepo = paymentRequestRepo;
            _bankAccountRepo = bankAccountRepo;
            _pointService = pointService;
            _jobService = jobService;
            _redis = redis;
            _hub = hub;
            _merchantService = merchantService;
            _accountDocService = accountDocService;
            //_paymentRequestSvc = paymentRequestService;
        }

        public async Task<MVPaymentTransaction> GetPaymentTransactionById(string orgId, string paymentTransactionId)
        {
            repository!.SetCustomOrgId(orgId);

            var r = new MVPaymentTransaction()
            {
                Status = "OK",
                Description = "Success"
            };

            if (!ServiceUtils.IsGuidValid(paymentTransactionId))
            {
                r.Status = "UUID_INVALID";
                r.Description = $"Payment Tx ID [{paymentTransactionId}] format is invalid";

                return r;
            }

            var result = await repository!.GetPaymentTransactionById(paymentTransactionId);
            if (result == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Payment Tx ID [{paymentTransactionId}] not found for the organization [{orgId}]";

                return r;
            }

            if (orgId != "global")
            {
                //Filter ว่า data ที่ส่งออกไปต้องเป็นของ orgId นั้น ๆ เท่าน้้น
                if (result.OrgId != orgId)
                {
                    r.Status = "ERROR_DATA_NOT_OWN_BY_ORG_ID";
                    r.Description = $"Payment Tx ID [{paymentTransactionId}] own by organization [{orgId}] --> [{result.OrgId}]";

                    return r;
                }
            }

            List<string> lines;
            try
            {
                lines = JsonSerializer.Deserialize<List<string>>(result.ProcessingMessages!) ?? new List<string>();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"ERROR1 - [{ex.Message}]");
                lines = [];
            }

            JsonElement rawInputObj;
            try
            {
                rawInputObj = JsonSerializer.Deserialize<JsonElement>(result.RawInput!);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"ERROR2 - [{ex.Message}]");
                rawInputObj = JsonSerializer.Deserialize<JsonElement>("{}");
            }


            result.ProcessingSteps = lines;
            result.RawInputObj = rawInputObj;

            result.ProcessingMessages = "";
            result.RawInput = "";

            r.PaymentTransaction = result;

            return r;
        }

        public async Task<List<MPaymentRequest>> GetPaymentRequestsForPaymentTx(string orgId, VMPaymentRequest param)
        {
            _paymentRequestRepo!.SetCustomOrgId(orgId);
            var result = await _paymentRequestRepo.GetPaymentRequestsForPaymentTx(param);

            return result;
        }

        private async Task UpdateDailyTxBalance(MPaymentTransaction pt, MBankAccount? bankAccount)
        {
            var orgId = "global"; //ให้ตรงกับ GetMerchantCurrentDailyTxBalance() ใน PaymentRequestService.cs
            var merchantId = pt.MerchantId;
            var bankAccountId = pt.PayInBankAccountId;
            var txAmount = pt.TxAmountDecimal ?? 0;
            double currentDailyTxAmount = 0;

            var merchantCacheKey = CacheHelper.CreateMerchantDailyTxKey(orgId, merchantId!);
            var bankAccountCacheKey = CacheHelper.CreatePayInBankAccountDailyTxKey(orgId, bankAccountId!);

            if (merchantId != null)
            {
                //สามารถ match merchant ได้ ให้เก็บ Daily Tx Balance ของ merchant ไว้ด้วย
                var currentMerchantDailyTxBalance = await _redis.GetObjectAsync<MTxBalance>(merchantCacheKey);
                if (currentMerchantDailyTxBalance == null)
                {
                    currentMerchantDailyTxBalance = new MTxBalance();
                }

                currentMerchantDailyTxBalance.TxCount += 1;
                currentMerchantDailyTxBalance.TxAmount += txAmount;

                await _redis.SetObjectAsync(merchantCacheKey, currentMerchantDailyTxBalance, TimeSpan.FromDays(1.1));
            }

            if (bankAccountId != null)
            {
                //สามารถ match bank account ได้ ให้เก็บ Daily Tx Balance ของ bank account ไว้ด้วย
                var currentBankAccountDailyTxBalance = await _redis.GetObjectAsync<MTxBalance>(bankAccountCacheKey);
                if (currentBankAccountDailyTxBalance == null)
                {
                    currentBankAccountDailyTxBalance = new MTxBalance();
                }

                currentBankAccountDailyTxBalance.TxCount += 1;
                currentBankAccountDailyTxBalance.TxAmount += txAmount;
                currentBankAccountDailyTxBalance.LastTxEpoch = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

                currentDailyTxAmount = (double) currentBankAccountDailyTxBalance.TxAmount;

                await _redis.SetObjectAsync(bankAccountCacheKey, currentBankAccountDailyTxBalance, TimeSpan.FromDays(1.1));
            }

            if (bankAccount != null)
            {
                //Check logic ว่ายอด daily balance เกิน limit, ถ้าเกินให้สร้าง job แจ้งเตือนให้ admin ของ merchant ทราบ
                var threshold = 0.95;
                double dailyTxAmountLimit = bankAccount.DailyQuota ?? 0;
                var thresholdAmount = (double) dailyTxAmountLimit * threshold;

                if (dailyTxAmountLimit > 0)
                {
                    if (currentDailyTxAmount > thresholdAmount)
                    {
                        var jobType = "Payment.DailyTxAmountLimitExceeded";
                        await CreatePaymentExceededLimitJob(orgId, jobType, bankAccount, pt, currentDailyTxAmount, threshold); //ให้มี threshold นิดหน่อยเพื่อป้องกันการสร้าง job ซ้ำ ๆ
                    }
                }
            }
        }

        public async Task<MVPaymentTransaction> RejectUnidentifiedPaymentTx(string orgId, string paymentTransactionId, MPaymentTransaction pmt)
        {
            repository!.SetCustomOrgId(orgId);

            var r = new MVPaymentTransaction()
            {
                Status = "OK",
                Description = "Success"
            };

            var existingPmt = await GetPaymentTransactionById(orgId, paymentTransactionId);
            if (existingPmt.Status != "OK")
            {
                return existingPmt;
            }

            var pmt1 = existingPmt.PaymentTransaction!;
            if (pmt1.Status != "UnIdentified")
            {
                r.Status = "ERROR_PAYMENT_TX_NOT_UNIDENTIFIED";
                r.Description = $"Payment Tx ID [{paymentTransactionId}] is not UnIdentified, current status=[{pmt.Status}]";

                return r;
            }

            pmt.Status = "Rejected";

            var pmt2 = await repository!.RejectPaymentTransactionById(paymentTransactionId, pmt);

            r.PaymentTransaction = pmt2;
            return r;
        }

        public async Task<MVPaymentTransaction> ApproveUnidentifiedPaymentTx(
            string orgId, 
            string paymentTransactionId, 
            string merchantId)
        {
            repository!.SetCustomOrgId(orgId);
            _bankAccountRepo!.SetCustomOrgId(orgId);

            var r = new MVPaymentTransaction()
            {
                Status = "OK",
                Description = "Success"
            };

            var paymentTx = await GetPaymentTransactionById(orgId, paymentTransactionId);
            if (paymentTx.Status != "OK")
            {
                return paymentTx;
            }

            var pmt = paymentTx.PaymentTransaction!;
            if (pmt.Status != "UnIdentified")
            {
                r.Status = "ERROR_PAYMENT_TX_NOT_UNIDENTIFIED";
                r.Description = $"Payment Tx ID [{paymentTransactionId}] is not UnIdentified, current status=[{pmt.Status}]";

                return r;
            }

            var merchant = await _merchantService!.GetMerchantById(orgId, merchantId);
            if (merchant.Status != "OK")
            {
                r.Status = merchant.Status;
                r.Description = merchant.Description;
                return r;
            }

            var mc = merchant.Merchant!;
            var merchantOrgId = mc.OrgId!;

            var ba = await _bankAccountRepo.GetBankAccountById(pmt.PayInBankAccountId!);
            if (ba == null)
            {
                r.Status = "ERROR_BANK_ACCOUNT_NOT_FOUND";
                r.Description = $"Bank Account ID [{pmt.PayInBankAccountId}] not found for the organization [{orgId}]";

                return r;
            }

            if (ba.AccountLevel == "Global")
            {
                if (mc.IncludeGlobalBankAccount != true)
                {
                    //ให้ดูด้วยว่า merchant นั้นใช้ global bank account ได้ด้วยหรือไม่ ถ้าไม่ได้ก็ return error กลับไป
                    r.Status = "ERROR_MERCHANT_NOT_ALLOW_GLOBAL_BANK_ACCOUNT";
                    r.Description = $"Merchant ID [{merchantId}] is not allowed to use Global Bank Account, Bank Account ID=[{ba.Id}]";

                    return r;
                }
            }
            else
            {
                //อยู่ใน list ของ merchant หรือไม่ ถ้าไม่อยู่ก็ return error กลับไป
                var merchantAllow = await _bankAccountRepo.GetMerchantsForBankAccount(pmt.PayInBankAccountId!);
                if (!merchantAllow.Any(x => x.MerchantId == merchantId))
                {
                    r.Status = "ERROR_MERCHANT_NOT_ALLOW_BANK_ACCOUNT";
                    r.Description = $"Merchant ID [{merchantId}] is not allowed to use Bank Account ID=[{ba.Id}]";
                    return r;
                }
            }

            pmt.OrgId = merchantOrgId; //เปลี่ยนเป็นของ merchant ที่เลือก จากของเดิมที่เป็น global เพราะ เป็น Unidentified Payment Tx
            pmt.Status = "Approved";
            pmt.MerchantId = mc.Id.ToString();
            pmt.Currency = "THB"; //ให้เป็น THB ไปก่อนเพราะว่า merchant มี wallet เดียว
            pmt.PayInFeePct = mc.PayinFeePct;
            pmt.PayInFee = (double) Math.Round((decimal) (pmt.TxAmount! * mc.PayinFeePct! / 100.0), 2, MidpointRounding.AwayFromZero);
            pmt.PayInTotalAmount = pmt.TxAmount - pmt.PayInFee;
            pmt.TxIsPeerToPeer = false;

            if (mc.DiscardCent)
            {
                //ที่ merchant มีการ config ไว้ว่าให้หักเศษสตางค์
                //เอาเศษสตางค์มาเป็น commission ด้วย

                var amount = (decimal) pmt.PayInTotalAmount!;
                var decimalPart = amount - Math.Truncate(amount);

                pmt.PayInFee += (double) decimalPart; //เอาเศษสตางค์มาเป็นค่าธรรมเนียม
                pmt.PayInTotalAmount = pmt.TxAmount - pmt.PayInFee; //คำนวณยอด Total ใหม่, ยอดออกมาควรเป็นจำนวนเต็ม
                pmt.DiscardCent = true;
            }

            pmt.PayInFeeDecimal = (decimal) pmt.PayInFee!;
            pmt.PayInTotalAmountDecimal = pmt.TxAmountDecimal - pmt.PayInFeeDecimal;
            pmt.PaymentRequestId = null; //เป็น Unidentified Payment Tx ที่ถูก Approve ให้เป็นของ merchant โดยตรง ไม่ได้ match กับ Payment Request ใด ๆ
            pmt.FeeDeductionSource = mc.PayInFeeWalletSource; //ไม่มี Payment Request ให้ copy มา เลยอ่านจาก merchant โดยตรง


            //UPdate cache - daily tx balance ของ merchant แต่ของ bank account ได้อัพเดตไปก่อนหน้าแล้วตอนที่สร้าง Payment Tx
            //เก็บ Daily Tx Balance ของ merchant และ bank account ไว้ด้วย เพื่อเอาไว้ใช้ตรวจสอบ limit ต่อวัน
            var oldBankAccountId = pmt.PayInBankAccountId;
            pmt.PayInBankAccountId = null; //ไม่ต้องอัพเดต daily tx balance ของ bank account อีกครั้งเพราะว่าอัพเดตไปแล้วตอนที่สร้าง Payment
            await UpdateDailyTxBalance(pmt, null);
            pmt.PayInBankAccountId = oldBankAccountId;


            //=== Update merchant & bank account wallet
            var mcWallet = await _pointService!.GetWalletByMerchantId(merchantOrgId, merchantId);
            if (mcWallet!.Status == "OK")
            {
                //ถ้าตั้งค่า FeeDeductionSource เป็น PointWallet ให้ credit เต็มจำนวนเข้า Merchant Wallet
                //แล้วแยกหักค่าธรรมเนียมออกจาก Point Wallet ต่างหาก (ปกติ fee จะถูกหักออกจากยอด credit ไปเลย)
                var useFeePointWalletPayin = (pmt.PayInFeeDecimal > 0) && (pmt.FeeDeductionSource == "PointWallet");

                var wallet = mcWallet.Wallet;
                var pointTx = new MPointTx()
                {
                    WalletId = wallet!.Id.ToString(),

                    TxAmount =  useFeePointWalletPayin ? (long) Math.Floor((decimal) pmt.TxAmount!) : (long)Math.Floor((decimal) pmt.PayInTotalAmount!), //เอาส่วนจำนวนเต็มมาเท่านั้น
                    //TxAmountDecimal ตรงนี้จะเป็นค่าที่หัก commission แล้ว เพื่อนำไปเป็นยอดที่เข้า wallet (ยกเว้นหักค่าธรรมเนียมจาก Point Wallet ให้ credit เต็ม)
                    TxAmountDecimal = useFeePointWalletPayin ? pmt.TxAmountDecimal : pmt.PayInTotalAmountDecimal,

                    Tags = $"PaymentTxId=[{pmt.Id}]",
                };

                await _pointService!.AddPoint(merchantOrgId, pointTx);

                if (useFeePointWalletPayin)
                {
                    var payinFeeWallet = await _pointService!.GetWalletByRefIdAndType(merchantOrgId, merchantId, "MerchantPoint");
                    if (payinFeeWallet!.Status == "OK")
                    {
                        var pointTxFee = new MPointTx()
                        {
                            WalletId = payinFeeWallet.Wallet!.Id.ToString(),
                            TxAmount = (long) Math.Floor((decimal) pmt.PayInFeeDecimal!),
                            TxAmountDecimal = pmt.PayInFeeDecimal,
                            Description = $"Unidentified payin fee ({pmt.PayInFeePct}%)",
                            Tags = $"PaymentTxId=[{pmt.Id}], FeeDeduction=[true]",
                        };
                        await _pointService!.DeductPoint(merchantOrgId, pointTxFee);
                    }
                }
            }

            var baWallet = await _pointService!.GetWalletByBankAccountId(orgId, pmt.PayInBankAccountId!);
            if (baWallet!.Status == "OK")
            {
                var wallet = baWallet.Wallet;
                var pointTx = new MPointTx()
                {
                    WalletId = wallet!.Id.ToString(),

                    TxAmount = 1, //นับจำนวนครั้งของ transaction เผื่อเอาไว้ใช้ check limit จำนวนครั้งต่อวัน
                    //TxAmountDecimal ตรงนี้จะเป็นค่าที่ยังไม่หัก fee เพื่อนำไปเป็นยอดที่เข้า wallet
                    TxAmountDecimal = pmt.TxAmountDecimal,

                    Tags = $"PaymentTxId=[{pmt.Id}]",
                };

                await _pointService!.AddPoint(orgId, pointTx);
            }

            //=== Trigger job
            var pmr = new MPaymentRequest()
            {
                Id = Guid.NewGuid(),
                RefId1 = pmt.Id.ToString(),
                RefId2 = "",
                RefId3 = "",

                MerchantId = mc.Id.ToString(),
                MerchantCode = mc.Code,
                MerchantName = mc.Name,

                RequestedAmount = pmt.TxAmount,
                GeneratedAmount = pmt.TxAmount,
            };

            var jobType = "Payment.Success";
            var job = _jobService!.CreatePaymentInSuccessJob(merchantOrgId, jobType, pmt, pmr!);
            pmt.JobId = job?.Id.ToString();

            var mpt = await repository!.ApprovePaymentTransactionById(paymentTransactionId, pmt);
            paymentTx.PaymentTransaction = mpt;

            var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
            var stream = $"JobSubmitted:{environment}:{jobType}";
            var message = JsonSerializer.Serialize(job);
            _ = await _redis.PublishMessageAsync(stream!, message);

            return paymentTx;
        }

        public async Task<MVPaymentTransaction> ProcessLinePaymentTxNotification(
            string orgId, 
            string bankAccountId, 
            MPaymentNotiLine paymentNotiLine,
            int previousHour)
        {
            //ณ จุดนี้เรายังไม่รู้ว่า transaction เป็นของ merchant ไหน
            _paymentRequestRepo!.SetCustomOrgId("global");
            _bankAccountRepo!.SetCustomOrgId("global");
//Console.WriteLine($"DEBUG1 - [{paymentNotiLine.MerchantId}], [{bankAccountId}]");

            decimal amt = paymentNotiLine.PaymentAmount ?? 0;
            var amtStr = amt.ToString("F2");

            //Acquire payment request lock here to prevent race condition
            //บางครั้ง มี payment request แล้วมีการ hack โดยยิง line noti เข้ามาซ้ำ ๆ ๆ ทำให้ topup เงินเข้าไปเกิน
            using var redPmrLock = await _redis.AcquireRedLockAsync(
                $"lock:ProcessLinePaymentTxNotification:{bankAccountId}:{amtStr}",  // resource
                TimeSpan.FromSeconds(2)   // lock expiry
            );

            if (!redPmrLock.IsAcquired)
            {
                var r = new MVPaymentTransaction()
                {
                    Status = "ERROR_ACQUIRED_RECORD",
                    Description = $"Unable to acquire record for bank account ID [{bankAccountId}], amount=[{amtStr}]",
                };

                return r;
            }

            DateTime? fromDate = null;
            if (previousHour > 0)
            {
                fromDate = DateTime.UtcNow.AddHours(-1 * previousHour);
            }

            var prParam = new VMPaymentRequest()
            {
                //ไม่ต้องระบุ merchantId เพราะว่าเรายังไม่รู้ว่า transaction นี้เป็นของ merchant ไหน
                MerchantId = paymentNotiLine.MerchantId, //ตรงนี้อาจจะมี merchantId มาด้วยจาก Line ก็ได้ เผื่อเอาไว้ใช้ match ได้ง่ายขึ้นหน่อย
                BankAccountId = bankAccountId,
                Status = "Pending",
                RefId1 = paymentNotiLine.RefId1,
                PayinRequestId = paymentNotiLine.PayinRequestId,
                
                GeneratedAmountStr = amtStr, //เอาเลขเศษสตางค์ไป match ด้วย
                FromDate = fromDate, //ถ้ามาจากการ approve แบบ manual เราจะไม่ระบุช่วงเวลาย้อนหลัง
                PayinIsPeerToPeer = false, //ให้หาแต่ payin request ที่ไม่ใช่ P2P
            };

            paymentNotiLine.PaymentRequestQuery = prParam;

            var paymentRequests = await GetPaymentRequestsForPaymentTx("global", prParam);
            var matchCount = paymentRequests.Count;
            var pendingMatchCount = 0;

            MPaymentRequest? pmr = null;
            List<string> lines = [];

            lines.Add($"STEP1 : Info -> Found [{matchCount}] payment request matche, BankAccountId=[{bankAccountId}], GeneratedAmount=[{prParam.GeneratedAmountStr}]");
            foreach (var pr in paymentRequests)
            {
                if (pr.Status == "Paid")
                {
                    //อาจจะเจอตัวที่จำนวนเงินเท่ากันแล้วชำระไปแล้ว
                    //ไม่ควรเจอ case นี้เพราะว่าเราเลือกแต่ Pending มาเท่านั้น
                    lines.Add($"STEP2 : Warning -> Found Satus=[{pr.Status}], PaymentRequestId=[{pr.Id.ToString()}], Amount=[{pr.GeneratedAmount}]");
                    continue;
                }

                if (pr.PayinBankAccountId != bankAccountId)
                {
                    //ไม่ควรเจอ case นี้เพราะว่าเรา select เฉพาะ bankAccountId ออกมาแล้ว
                    lines.Add($"STEP3 : Warning -> Different BankAccountId BankAccountId=[{pr.PayinBankAccountId}], PaymentRequestId=[{pr.Id.ToString()}], Amount=[{pr.GeneratedAmount}]");
                    continue;
                }

                if (pr.Status == "Pending")
                {
                    var pmrId = pr.Id.ToString()!;
                    lines.Add($"STEP4 : Success -> Found Satus=[{pr.Status}], BankAccountId=[{pr.PayinBankAccountId}], Amount=[{pr.GeneratedAmount}]");

                    pendingMatchCount++; //นับที่เจอ Pending จริง ๆ ที่ยอดเท่ากัน
                    pmr = pr; //pmr จะเจอตัวสุดท้ายที่เป็น Pending matched

                    //ให้วนไปเรื่อย ๆ เพื่อจะดูว่า match ได้ทั้งหมดกี่รายการโดยที่ไม่ต้อง break ออก
                    //break;
                }
            }

            if (pendingMatchCount != 1)
            {
                //ทำเสมือนว่า match ไม่เจอไปเลย ถ้าไม่เจอ หรือ เจอมากกว่า 1 รายการ
                //มันจะกลายเป็น logic เดียวกันกับ UnIdentified ไปเลย
                pmr = null;
            }

            lines.Add($"STEP4-1 : Info -> Found [{pendingMatchCount}] pending payment request");

            var pt = new MPaymentTransaction()
            {
                Status = "UnIdentified",
                Direction = "PayIn",
                Currency = "THB",
                //TxAmount = (double) paymentNotiLine?.PaymentAmount!,
                TxAmount = (double)(paymentNotiLine?.PaymentAmount ?? 0m),
                TxAmountDecimal = paymentNotiLine?.PaymentAmount,
                FromBankAccountNo = paymentNotiLine?.SourceBankAccountNo,
                FromBankCode = paymentNotiLine?.SourceBankCode,
                StatusReason = $"Matched [{pendingMatchCount}] pending payment request",
                MerchantId = paymentNotiLine?.MerchantId, //เป็น null ได้ถ้า agent ไม่ได้ match กับ merchant ใด ๆ
            };

            var tmpOrgId = "global"; //ให้เป็น global ไปก่อนเพราะว่าเรายังไม่รู้ว่า transaction นี้เป็นของ merchant ไหน
            if (paymentNotiLine?.AgentOrgId! != null)
            {
                tmpOrgId = paymentNotiLine?.AgentOrgId!;
            }

            repository!.SetCustomOrgId(tmpOrgId); //ให้เป็นของ OrgId ของ agent ไปถ้า match pament request ไม่ได้
            var bankAccount = await _bankAccountRepo.GetBankAccountById(bankAccountId);

            if (pmr != null)
            {
                repository!.SetCustomOrgId(pmr.OrgId!); //ตรงนี้เป็น orgId ของ Merchant

                pt.Status = "Identified";
                pt.Currency = pmr.Currency;
                pt.PayInFeePct = pmr.PayInFeePct;
                pt.PayInFee = (double) Math.Round((decimal) (pt.TxAmount * pmr.PayInFeePct! / 100.0), 2, MidpointRounding.AwayFromZero);
                pt.PayInTotalAmount = pt.TxAmount - pt.PayInFee;

                pt.RefId1 = pmr.RefId1;
                pt.RefId2 = pmr.RefId2; 
                pt.RefId3 = pmr.RefId3;
                pt.TxIsPeerToPeer = pmr.PayinIsPeerToPeer;

                pt.PayerName = pmr.PayerName;

                if (pmr.DiscardCent)
                {
                    //ที่ merchant มีการ config ไว้ว่าให้หักเศษสตางค์
                    //เอาเศษสตางค์มาเป็น commission ด้วย

                    var amount = (decimal) pt.PayInTotalAmount;
                    var decimalPart = amount - Math.Truncate(amount);

                    pt.PayInFee += (double) decimalPart; //เอาเศษสตางค์มาเป็นค่าธรรมเนียม
                    pt.PayInTotalAmount = pt.TxAmount - pt.PayInFee; //คำนวณยอด Total ใหม่, ยอดออกมาควรเป็นจำนวนเต็ม
                    pt.DiscardCent = true;
                }

                pt.PayInFeeDecimal = (decimal) pt.PayInFee!;
                pt.PayInTotalAmountDecimal = pt.TxAmountDecimal - pt.PayInFeeDecimal;

                pt.PayInBankAccountId = pmr.PayinBankAccountId;
                pt.PayInBankCode = pmr.PayinBankCode;
                pt.PayInBankAccountNo = pmr.PayinBankAccountNo;
                pt.PayInBankAccountName = pmr.PayinBankAccountName;
                pt.PayInPromptPayId = pmr.PayinPromptPayId;
                pt.PaymentRequestId = pmr.Id.ToString();

                pt.MerchantId = pmr.MerchantId;
                pt.FeeDeductionSource = pmr.FeeDeductionSource;

                lines.Add($"STEP5 : Info -> Found TxAmount=[{pt.TxAmountDecimal}], PayInFeePct=[{pmr.PayInFeePct}], PayInFee=[{pt.PayInFeeDecimal}], PayInTotal=[{pt.PayInTotalAmountDecimal}]");
            }
            else
            {
                //ตรงนี้คือโอนเงินเข้ามาเฉย ๆ ไม่ผ่านการแสกน QR ที่ออกโดยระบบ
                lines.Add($"STEP6 : Info -> No payment request found [{matchCount}], BankAccountId=[{bankAccountId}], GeneratedAmount=[{prParam.GeneratedAmountStr}]");
                if (bankAccount == null)
                {
                    lines.Add($"STEP7 : Info -> Unable to find bank account, BankAccountId=[{bankAccountId}], GeneratedAmount=[{prParam.GeneratedAmountStr}]");                    
                }
                else
                {
                    lines.Add($"STEP8 : Info -> Only able to identify bank account, BankAccountId=[{bankAccountId}], GeneratedAmount=[{prParam.GeneratedAmountStr}]");                    

                    pt.PayInBankAccountId = bankAccountId;
                    pt.PayInBankCode = bankAccount.BankCode;
                    pt.PayInBankAccountNo = bankAccount.AccountNumber;
                    pt.PayInBankAccountName = bankAccount.AccountName;
                    pt.PayInPromptPayId = bankAccount.PromptPayId;
                    pt.TxIsPeerToPeer = false;
                }
            }

            var merchantOrgId = "";
            var bankAccountOrgId = "global";

            MVWallet? mcWallet = null;
            MVWallet? baWallet = null;

            if (pmr != null)
            {
                //ตรงนี้มีการ match merchant ได้
                var merchantId = pmr.MerchantId!;
                merchantOrgId = pmr.OrgId!;

                //TODO : ตอนนี้มีแค่ wallet เดียวแต่ merchant, อนาคตถ้าต้องมี wallet ตาม currency ก็ต้องเปลี่ยนตรงนี้หน่อยนะ
                mcWallet = await _pointService!.GetWalletByMerchantId(merchantOrgId, merchantId);
                if (mcWallet!.Status != "OK")
                {
                    //TODO : ให้มี alert flag ใน Payment Tx หน่อย
                    lines.Add($"STEP9 : Error -> No wallet found, MerchantId=[{merchantId}], MerchantOrgId=[{merchantOrgId}]");
                }

                baWallet = await _pointService!.GetWalletByBankAccountId(bankAccountOrgId, bankAccountId);
                if (baWallet!.Status != "OK")
                {
                    //TODO : ให้มี alert flag ใน Payment Tx หน่อย
                    lines.Add($"STEP10 : Error -> No wallet found, BankAccountId=[{bankAccountId}], BankAccountOrgId=[{bankAccountOrgId}]");
                }
            }

            pt.RawInput = JsonSerializer.Serialize(paymentNotiLine); //"{}";
            pt.ProcessingMessages = JsonSerializer.Serialize(lines);

            //เก็บ Daily Tx Balance ของ merchant และ bank account ไว้ด้วย เพื่อเอาไว้ใช้ตรวจสอบ limit ต่อวัน
            await UpdateDailyTxBalance(pt, bankAccount);


            //สร้าง job ตรงนี้ พร้อมส่ง jobId ให้กับ Payment Tx เผื่อเอาไว้ใช้ดู log การ process ในแต่ละ step ได้ง่ายขึ้น
            var jobType = "Payment.Unidentified";
            if (pt.Status == "Identified")
            {
                jobType = "Payment.Success";
            }
            var job = _jobService!.CreatePaymentInSuccessJob(merchantOrgId, jobType, pt, pmr!);
            pt.JobId = job?.Id.ToString();


            //=== Create Payment Tx
            var mpt = await repository!.AddPaymentTransaction(pt);

            var mvPt = new MVPaymentTransaction()
            {
                Status = "OK",
                Description = "Success",
                PaymentTransaction = mpt,
            };

            if ((pmr != null) && (mpt != null))
            {
                var pmrId = pmr.Id.ToString()!;

                //ตรงนี้จะเป็น Identified ได้เสมอ
                var paymentTxId = mpt.Id.ToString()!;
                var _ = await _paymentRequestRepo.UpdatePaymentRequestPaidStatusById(pmrId, paymentTxId);

                if (mcWallet != null)
                {
                    //ถ้าตั้งค่า FeeDeductionSource เป็น PointWallet ให้ credit เต็มจำนวนเข้า Merchant Wallet
                    //แล้วแยกหักค่าธรรมเนียมออกจาก Point Wallet ต่างหาก (ปกติ fee จะถูกหักออกจากยอด credit ไปเลย)
                    var useFeePointWalletPayin = (pt.PayInFeeDecimal > 0) && (pt.FeeDeductionSource == "PointWallet");

                    var wallet = mcWallet.Wallet;
                    var pointTx = new MPointTx()
                    {
                        WalletId = wallet!.Id.ToString(),

                        TxAmount =  useFeePointWalletPayin ? (long) Math.Floor((decimal) pt.TxAmount!) : (long)Math.Floor((decimal) pt.PayInTotalAmount!), //เอาส่วนจำนวนเต็มมาเท่านั้น
                        //TxAmountDecimal ตรงนี้จะเป็นค่าที่หัก commission แล้ว เพื่อนำไปเป็นยอดที่เข้า wallet (ยกเว้นหักค่าธรรมเนียมจาก Point Wallet ให้ credit เต็ม)
                        TxAmountDecimal = useFeePointWalletPayin ? pt.TxAmountDecimal : pt.PayInTotalAmountDecimal,

                        Tags = $"PaymentTxId=[{paymentTxId}], RefId1=[{pt.RefId1}]",
                    };

                    await _pointService!.AddPoint(merchantOrgId, pointTx);

                    if (useFeePointWalletPayin)
                    {
                        var payinFeeWallet = await _pointService!.GetWalletByRefIdAndType(merchantOrgId, pmr.MerchantId!, "MerchantPoint");
                        if (payinFeeWallet!.Status == "OK")
                        {
                            var pointTxFee = new MPointTx()
                            {
                                WalletId = payinFeeWallet.Wallet!.Id.ToString(),
                                TxAmount = (long) Math.Floor((decimal) pt.PayInFeeDecimal!),
                                TxAmountDecimal = pt.PayInFeeDecimal,
                                Description = $"Line payin fee ({pt.PayInFeePct}%)",
                                Tags = $"PaymentTxId=[{paymentTxId}], FeeDeduction=[true], RefId1=[{pt.RefId1}]",
                            };
                            await _pointService!.DeductPoint(merchantOrgId, pointTxFee);
                        }
                    }
                }

                if (baWallet != null)
                {
                    var wallet = baWallet.Wallet;
                    var pointTx = new MPointTx()
                    {
                        WalletId = wallet!.Id.ToString(),

                        TxAmount = 1, //นับจำนวนครั้งของ transaction เผื่อเอาไว้ใช้ check limit จำนวนครั้งต่อวัน
                        //TxAmountDecimal ตรงนี้จะเป็นค่าที่ยังไม่หัก fee เพื่อนำไปเป็นยอดที่เข้า wallet
                        TxAmountDecimal = pt.TxAmountDecimal,

                        Tags = $"PaymentTxId=[{paymentTxId}], RefId1=[{pt.RefId1}]",
                    };

                    await _pointService!.AddPoint(bankAccountOrgId, pointTx);
                }
            }

            var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
            var stream = $"JobSubmitted:{environment}:{jobType}";
            var message = JsonSerializer.Serialize(job);
            _ = await _redis.PublishMessageAsync(stream!, message);

            //Notify กลับไปที่ฝั่ง browser ผ่าน SignalR
            if (pmr != null)
            {
                var sessionId = pmr!.Id.ToString();
                Console.WriteLine($"DEBUG1 - [Notify] for sessionId=[{sessionId}]");
                await _hub.Clients
                    .Group($"payment:{sessionId}")
                    .SendAsync(
                        "payment.completed",
                        new
                        {
                            sessionId,
                            amount = pmr.GeneratedAmount
                        });

                Console.WriteLine($"DEBUG2 - [Notify] for sessionId=[{sessionId}]");
            }

            return mvPt;
        }

        private async Task<MJob> CreatePaymentExceededLimitJob(
            string orgId, string jobType, 
            MBankAccount bankAccount, 
            MPaymentTransaction pmt,
            double currentDailyTxAmount,
            double threshold)
        {
            double dailyTxAmountLimit = bankAccount.DailyQuota ?? 0;
            var thresholdAmount = (double) dailyTxAmountLimit * threshold;

            var job = new MJob()
            {
                Name = $"{Guid.NewGuid()}",
                Description = "PaymentTransaction.CreatePaymentExceededLimitJob()",
                Type = jobType,
                Status = "Pending",
                Tags = jobType,

                Parameters =
                [
                    new NameValue { Name = "ORG_ID", Value = orgId },
                    new NameValue { Name = "PMT_ID", Value = pmt?.Id.ToString() },
                    new NameValue { Name = "CURRENT_DAILY_TX_AMOUNT", Value = currentDailyTxAmount.ToString() },
                    new NameValue { Name = "THRESHOLD_RATIO", Value = threshold.ToString() },
                    new NameValue { Name = "THRESHOLD_AMOUNT", Value = thresholdAmount.ToString() },

                    new NameValue { Name = "BANK_ACCOUNT_ID", Value = bankAccount?.Id.ToString() },
                    new NameValue { Name = "BANK_ACCOUNT_NAME", Value = bankAccount?.AccountName },
                    new NameValue { Name = "BANK_ACCOUNT_NO", Value = bankAccount?.AccountNumber },
                    new NameValue { Name = "BANK_ACCOUNT_DAILY_QUOTA", Value = bankAccount?.DailyQuota.ToString() },
                    new NameValue { Name = "BANK_CODE", Value = bankAccount?.BankCode },
                ]
            };

            //trigger job ให้ทำงานทันที
            var result = _jobService!.AddJob(orgId, job, false); 
            var newJob = result?.Job!;

            var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
            var stream = $"JobSubmitted:{environment}:{jobType}";
            var message = JsonSerializer.Serialize(job);
            _ = await _redis.PublishMessageAsync(stream!, message);

            return newJob;
        }

        public async Task<List<MPaymentTransaction>> GetPaymentTransactions(string orgId, VMPaymentTransaction param)
        {
            repository!.SetCustomOrgId(orgId);
            var result = await repository!.GetPaymentTransactions(param);

            // ลบ ResponseData ออกเพื่อลด payload
            result.ForEach(p => 
            { 
                p.ProcessingMessages = "";
                p.RawInput = "";
            });

            // ถ้าไม่ใช่ global ให้เหลือเฉพาะรายการของ orgId นั้น
            if (orgId != "global")
            {
                //ป้องกันความผิดพลาดไม่ให้ payment request ของ org หนึ่งไปโผล่ในอีก org หนึ่ง
                result.RemoveAll(p => p.OrgId != orgId);
            }

            return result;
        }

        public async Task<int> GetPaymentTransactionCount(string orgId, VMPaymentTransaction param)
        {
            repository!.SetCustomOrgId(orgId);
            var result = await repository!.GetPaymentTransactionCount(param);

            return result;
        }

        public async Task<MVPaymentTransaction> UpdatePaymentTransactionById(string orgId, string paymentTransactionId, MPaymentTransaction paymentTransaction)
        {
            repository!.SetCustomOrgId(orgId);

            var r = new MVPaymentTransaction()
            {
                Status = "OK",
                Description = "Success"
            };

            if (!ServiceUtils.IsGuidValid(paymentTransactionId))
            {
                r.Status = "UUID_INVALID";
                r.Description = $"Payment Tx ID [{paymentTransactionId}] format is invalid";

                return r;
            }

            var result = await repository!.UpdatePaymentTransactionById(paymentTransactionId, paymentTransaction);
            if (result == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Payment Tx ID [{paymentTransactionId}] not found for the organization [{orgId}]";

                return r;
            }

            r.PaymentTransaction = result;

            return r;
        }

        private async Task<MVWallet> GetWallet(MPaymentRequest payment)
        {
            var orgId = payment.OrgId!;

            var result = new MVWallet()
            {
                Status = "OK",
                Description = "Success",
            };

            var mcWallet = await _pointService!.GetWalletByMerchantId(orgId, payment.MerchantId!);
            if (mcWallet!.Status != "OK")
            {
                result.Status = mcWallet.Status;
                result.Description = $"Failed to get merchant wallet, MerchantId=[{payment.MerchantId}]";
                return result;
            }

            return mcWallet;
        }

        private async Task<MVPaymentTransaction> ProcessPeer2PeerPaymentApprove(string orgId, MPaymentRequest payin)
        {
            _paymentRequestRepo!.SetCustomOrgId(orgId);
            repository!.SetCustomOrgId(orgId);
        
            var r = new MVPaymentTransaction()
            {
                Status = "OK",
                Description = "Success",
            };

            var payinId = payin.Id.ToString();
            var payoutId = payin.PayinPeer2PeerPayoutId;

            if (payoutId == null)
            {
                r.Status = "ERROR_P2P_PAYMENT_REQUEST_ID_NOT_FOUND";
                r.Description = $"No P2P Pay-Out for this Payment Request ID [{payinId}]";

                return r;
            }

            _paymentRequestRepo!.SetCustomOrgId("global"); //ส่งเป็น global เพราะว่าให้ดึง payout request ที่อยู่ต่าง merchant ออกมาได้ด้วย
            var payoutRequest = await _paymentRequestRepo!.GetPaymentRequestById(payoutId);
            _paymentRequestRepo!.SetCustomOrgId(orgId); //เปลี่ยนกลับเป็น orgId ของ merchant เดิม
            if (payoutRequest == null)
            {
                r.Status = "ERROR_P2P_PAYMENT_REQUEST_NOT_FOUND";
                r.Description = $"No P2P Pay-Out for this Payment Request ID [{payinId}]";

                return r;
            }

            if (payoutRequest.Status != "Pending")
            {
                r.Status = "ERROR_P2P_PAYMENT_REQUEST_NOT_PENDING";
                r.Description = $"P2P Pay-Out for this Payment Request ID [{payinId}] is not in Pending status";

                return r;
            }

            var requestAmt = (decimal?) payin.GeneratedAmount;
            requestAmt ??= 0;

            var payinFeePct = (decimal?) payin.PayInFeePct;
            payinFeePct ??= 0;
            var payinFee = requestAmt * payinFeePct/100;

            var payoutFeePct = (decimal?) payoutRequest.PayoutFeePct;
            payoutFeePct ??= 0;
            var payoutFee = requestAmt * payoutFeePct/100;;

            var payinWallet = await GetWallet(payin);
            if (payinWallet.Status != "OK")
            {
                r.Status = payinWallet.Status;
                r.Description = payinWallet.Description;

                return r;
            }

            var payoutWallet = await GetWallet(payoutRequest);
            if (payoutWallet.Status != "OK")
            {
                r.Status = payoutWallet.Status;
                r.Description = payoutWallet.Description;
                
                return r;
            }

            //ถ้าตั้งค่า FeeDeductionSource เป็น PointWallet ให้แยกหักค่าธรรมเนียมออกจาก Point Wallet ของ merchant นั้น ๆ
            //เงินต้นยังคงเข้า/ออกที่ Merchant Wallet เหมือนเดิมเสมอ (ไม่เกี่ยวกับ FeeDeductionSource)
            var useFeePointWalletPayin = (payinFee > 0) && (payin.FeeDeductionSource == "PointWallet");
            var useFeePointWalletPayout = (payoutFee > 0) && (payoutRequest.FeeDeductionSource == "PointWallet");

            var payinMcTopupAmt = useFeePointWalletPayin ? requestAmt : requestAmt - payinFee;
            var payoutMcDeductAmt = useFeePointWalletPayout ? requestAmt : requestAmt + payoutFee;

            MVWallet? payinFeeWallet = null;
            if (useFeePointWalletPayin)
            {
                payinFeeWallet = await _pointService!.GetWalletByRefIdAndType(payin.OrgId!, payin.MerchantId!, "MerchantPoint");
                if (payinFeeWallet!.Status != "OK")
                {
                    r.Status = payinFeeWallet.Status;
                    r.Description = $"Failed to get point wallet, MerchantId=[{payin.MerchantId}]";
                    return r;
                }
            }

            MVWallet? payoutFeeWallet = null;
            if (useFeePointWalletPayout)
            {
                payoutFeeWallet = await _pointService!.GetWalletByRefIdAndType(payoutRequest.OrgId!, payoutRequest.MerchantId!, "MerchantPoint");
                if (payoutFeeWallet!.Status != "OK")
                {
                    r.Status = payoutFeeWallet.Status;
                    r.Description = $"Failed to get point wallet, MerchantId=[{payoutRequest.MerchantId}]";
                    return r;
                }

                var payoutFeeCurrentBalance = payoutFeeWallet.Wallet?.PointBalanceDecimal;
                payoutFeeCurrentBalance ??= 0;
                if (payoutFeeCurrentBalance < payoutFee)
                {
                    r.Status = "ERROR_INSUFFICIENT_BALANCE";
                    r.Description = $"Point wallet has insufficient balance for fee, MerchantId=[{payoutRequest.MerchantId}], CurrentBalance=[{payoutFeeCurrentBalance}], RequiredAmount=[{payoutFee}]";
                    return r;
                }
            }

            var payoutMcCurrentBalance = payoutWallet.Wallet?.PointBalanceDecimal;
            payoutMcCurrentBalance ??= 0;

            //Check ยอด wallet balance ของ merchant payout ดูว่าสามารถตัดยอดได้หรือไม่
            if (payoutMcCurrentBalance < payoutMcDeductAmt)
            {
                r.Status = "ERROR_INSUFFICIENT_BALANCE";
                r.Description = $"Merchant wallet has insufficient balance, MerchantId=[{payoutRequest.MerchantId}], CurrentBalance=[{payoutMcCurrentBalance}], RequiredAmount=[{payoutMcDeductAmt}]";
                return r;
            }


            //สร้าง payment tx ทั้ง payin และ payout (เพื่อเอาไว้ทำพวก revenue report)
            var payInPmt = new MPaymentTransaction()
            {
                Status = "Identified",
                Direction = "PayIn",
                Currency = "THB",
                TxAmount = (double) requestAmt,
                TxAmountDecimal = requestAmt,
                FromBankAccountNo = "",
                FromBankCode = "",
                ProcessingMessages = "[]",
                RawInput = "{}",
                PayInFeePct = (double) payinFeePct,
                PayInFee = (double) payinFee,
                PayInFeeDecimal = (decimal) payinFee,
                PayInTotalAmount = (double) requestAmt - (double) payinFee,
                PayInTotalAmountDecimal = requestAmt - payinFee,
                PayInBankCode = payin.PayinBankCode,
                PayInBankAccountNo = payin.PayinBankAccountNo,
                PayInBankAccountName = payin.PayinBankAccountName,
                PayInPromptPayId = payin.PayinPromptPayId,
                PaymentRequestId = payinId,
                MerchantId = payin.MerchantId,
                FeeDeductionSource = payin.FeeDeductionSource,

                RefId1 = payin.RefId1,
                RefId2 = payin.RefId2,
                RefId3 = payin.RefId3,
                PayerName = payin.PayerName,
                TxIsPeerToPeer = payin.PayinIsPeerToPeer,
            };

            //Notify payment.success และ payout.success กลับไปหา merchant ด้วย
            var jobType = "Payment.Success";
            var pmtSuccessJob = _jobService!.CreatePaymentInSuccessJob(payin.OrgId!, jobType, payInPmt, payin!);
            payInPmt.JobId = pmtSuccessJob?.Id.ToString();

            var _0 = await repository!.AddPaymentTransaction(payInPmt);

            //ยิง Payment.Success event
            var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
            var stream = $"JobSubmitted:{environment}:{jobType}";
            var message = JsonSerializer.Serialize(pmtSuccessJob);
            var _1 = await _redis.PublishMessageAsync(stream!, message);



            //=============== สร้าง payment tx payout (เพื่อเอาไว้ทำพวก revenue report)
            //TODO : ใช้ฟีลด์ override
            var payOutPmt = new MPaymentTransaction()
            {
                TxAmount = (double) requestAmt,
                TxAmountDecimal = requestAmt,
                FromBankAccountNo = "UNKNOWN",
                FromBankCode = "UNKNOWN",
                PaymentRequestId = payoutId,

                MerchantId = payoutRequest.MerchantId,
                FeeDeductionSource = payoutRequest.FeeDeductionSource,

                PayOutFeePct = (double) payoutFeePct,
                PayoutFeeDecimal = payoutFee,
                PayOutFee = (double) payoutFee,
                PayOutTotalAmount = (double) requestAmt,
                PayOutTotalAmountDecimal = requestAmt,
                PayOutBankAccountId = "UNKNOWN",

                PayInBankCode = payoutRequest.PayinBankCode,
                PayInBankAccountNo = payoutRequest.PayinBankAccountNo,
                PayInBankAccountName = payoutRequest.PayinBankAccountName,
                PayInPromptPayId = payoutRequest.PayinPromptPayId,

                PayOutBankCode = payin.PayinBankCode,
                PayOutBankAccountNo = payin.PayinBankAccountNo,
                PayOutBankAccountName = payin.PayinBankAccountName,
                PayOutPromptPayId = payin.PayinPromptPayId,

                TxIsPeerToPeer = true,
                PayoutFeePayer = "Merchant", //ตรงนี้ merchant รับเสมอ

                RefId1 = payoutRequest.RefId1,
                RefId2 = payoutRequest.RefId2,
                RefId3 = payoutRequest.RefId3,

                Status = "Approved",
                Direction = "PayOut",
                Currency = "THB",
            };

            if (payoutRequest.IsPayInBankAccountOverride)
            {
                payOutPmt.PayInBankCode = payoutRequest.PayinBankCodeOverride;
                payOutPmt.PayInBankAccountNo = payoutRequest.PayinBankAccountNoOverride;
                payOutPmt.PayInBankAccountName = payoutRequest.PayinBankAccountNameOverride;
                payOutPmt.PayInPromptPayId = payoutRequest.PayinPromptPayIdOverride;
            }

            //Notify payment.success และ payout.success กลับไปหา merchant ด้วย
            var jobType2 = "PaymentOut.Success";
            var pmtSuccessJob2 = _jobService!.CreatePayOutSuccessJob(payoutRequest.OrgId!, jobType2, payOutPmt, payoutRequest!);
            payOutPmt.JobId = pmtSuccessJob2?.Id.ToString();

            repository.SetCustomOrgId(payoutRequest.OrgId!); //ต้อง set ตรงนี้เพราะว่า document อยู่คนละ org กันได้กับ payin
            var _2 = await repository!.AddPaymentTransaction(payOutPmt);
            repository!.SetCustomOrgId(orgId);

            //ยิง PaymentOut.Success event
            var environment2 = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
            var stream2 = $"JobSubmitted:{environment2}:{jobType2}";
            var message2 = JsonSerializer.Serialize(pmtSuccessJob2);
            var _3 = await _redis.PublishMessageAsync(stream2!, message2);
            //====================


            //==== topup ยอดเงิน (include payin fee) ไปยัง merchant ที่เอาเงินเข้า
            var pointTx0 = new MPointTx()
            {
                WalletId = payinWallet.Wallet!.Id.ToString(),

                TxAmount =  (long) Math.Floor((decimal) payinMcTopupAmt), //เอาส่วนจำนวนเต็มมาเท่านั้น
                TxAmountDecimal = payinMcTopupAmt,

                Description = $"{requestAmt} - {payinFee} (fee={payinFeePct}%)",
                Tags = $"PaymentTxId=[{payInPmt.Id}], RefId1=[{payInPmt.RefId1}]",
            };
            var addResult = await _pointService!.AddPoint(payin.OrgId!, pointTx0);
            if (addResult.Status != "OK")
            {
                r.Status = addResult.Status;
                r.Description = addResult.Description;

                return r;
            }

            if (useFeePointWalletPayin)
            {
                //หักค่าธรรมเนียม payin แยกออกจาก Point Wallet ของ merchant ที่เอาเงินเข้า
                var pointTxPayinFee = new MPointTx()
                {
                    WalletId = payinFeeWallet!.Wallet!.Id.ToString(),
                    TxAmount = (long) Math.Floor((decimal) payinFee),
                    TxAmountDecimal = payinFee,
                    Description = $"P2P payin fee ({payinFeePct}%)",
                    Tags = $"PaymentTxId=[{payInPmt.Id}], FeeDeduction=[true], RefId1=[{payInPmt.RefId1}]",
                };
                var payinFeeDeductResult = await _pointService!.DeductPoint(payin.OrgId!, pointTxPayinFee);
                if (payinFeeDeductResult.Status != "OK")
                {
                    r.Status = payinFeeDeductResult.Status;
                    r.Description = $"Failed to deduct payin fee from Point Wallet, {payinFeeDeductResult.Description}";

                    return r;
                }
            }

            //==== Deduct ยอดเงิน (include payout fee) ออกจาก merchant ที่เอาเงินออก
            var pointTx1 = new MPointTx()
            {
                WalletId = payoutWallet.Wallet!.Id.ToString(),

                TxAmount =  (long) Math.Floor((decimal) payoutMcDeductAmt), //เอาส่วนจำนวนเต็มมาเท่านั้น
                TxAmountDecimal = payoutMcDeductAmt,

                Description = $"{requestAmt} + {payoutFee} (fee={payoutFeePct}%)",
                Tags = $"PayOutRequestId=[{payoutRequest.Id}], RefId1=[{payOutPmt.RefId1}]",
            };
            var deductResult = await _pointService!.DeductPoint(payoutRequest.OrgId!, pointTx1);
            if (deductResult.Status != "OK")
            {
                r.Status = deductResult.Status;
                r.Description = deductResult.Description;

                return r;
            }

            if (useFeePointWalletPayout)
            {
                //หักค่าธรรมเนียม payout แยกออกจาก Point Wallet ของ merchant ที่เอาเงินออก
                var pointTxPayoutFee = new MPointTx()
                {
                    WalletId = payoutFeeWallet!.Wallet!.Id.ToString(),
                    TxAmount = (long) Math.Floor((decimal) payoutFee),
                    TxAmountDecimal = payoutFee,
                    Description = $"P2P payout fee ({payoutFeePct}%)",
                    Tags = $"PayOutRequestId=[{payoutRequest.Id}], FeeDeduction=[true], RefId1=[{payOutPmt.RefId1}]",
                };
                var payoutFeeDeductResult = await _pointService!.DeductPoint(payoutRequest.OrgId!, pointTxPayoutFee);
                if (payoutFeeDeductResult.Status != "OK")
                {
                    r.Status = payoutFeeDeductResult.Status;
                    r.Description = $"Failed to deduct payout fee from Point Wallet, {payoutFeeDeductResult.Description}";

                    return r;
                }
            }

            _paymentRequestRepo!.SetCustomOrgId("global"); //ส่งเป็น global เพราะว่าให้ดึง payout request ที่อยู่ต่าง merchant ออกมาได้ด้วย
            var existingPayout = await _paymentRequestRepo!.ProcessPartialPayoutHistory(payoutRequest!, payin, "Approve");
            _paymentRequestRepo!.SetCustomOrgId(orgId); //เปลี่ยนกลับเป็น orgId ของ merchant เดิม
            if (existingPayout == null)
            {
                r.Status = "ERROR_P2P_PAYMENT_REQUEST_UPDATE";
                r.Description = $"Unable to update P2P Pay-Out for this Payment Request ID [{payinId}]";

                return r;
            }

            //สร้าง QR ใหม่
            IQrGenerator qrGenerator;
            QrGeneratorResult? qrResult = null;
            var destBa = GetBankAccount(payoutRequest);
//Console.WriteLine($"DEBUG_A - [{destBa.PromptPayId}]");
            if (!string.IsNullOrEmpty(destBa.PromptPayId))
            {
//Console.WriteLine($"DEBUG_B - [{destBa.PromptPayId}]");
                var tmpPr = new MPaymentRequest()
                {
                    RefId = payoutRequest.RefId1,
                    GeneratedAmount = (double) payoutRequest.PayOutTotalAmountDecimalP2P!,
                };

                qrGenerator = new QrGeneratorPromptPay(tmpPr, destBa);
                qrResult = qrGenerator.Generate();
                payoutRequest.QrCodeP2P = qrResult?.QrPayload;

                _paymentRequestRepo!.SetCustomOrgId("global"); //ส่งเป็น global เพราะว่าให้ดึง payout request ที่อยู่ต่าง merchant ออกมาได้ด้วย
                var existingPayout2 = await _paymentRequestRepo!.UpdateQrCodeByIdForP2P(payoutId, payoutRequest!);
                _paymentRequestRepo!.SetCustomOrgId(orgId); //เปลี่ยนกลับเป็น orgId ของ merchant เดิม
                if (existingPayout2 == null)
                {
                    r.Status = "ERROR_P2P_QR_PAYMENT_REQUEST_UPDATE";
                    r.Description = $"Unable to update P2P Pay-Out for this Payment Request ID [{payinId}]";

                    return r;
                }
//Console.WriteLine($"DEBUG_C - [{payoutRequest.QrCodeP2P}]");
            }
//Console.WriteLine($"DEBUG_D - [{payoutRequest.QrCodeP2P}]");

            return r;
        }

        private static MBankAccount GetBankAccount(MPaymentRequest payout)
        {
            var ba = new MBankAccount()
            {
                BankCode = payout.PayinBankCode,
                AccountName = payout.PayinBankAccountName,
                AccountNumber = payout.PayinBankAccountNo,
                PromptPayId = payout.PayinPromptPayId,
            };

            if (payout.IsPayInBankAccountOverride)
            {
                ba.BankCode = payout.PayinBankCodeOverride;
                ba.AccountName = payout.PayinBankAccountNameOverride;
                ba.AccountNumber = payout.PayinBankAccountNoOverride;
                ba.PromptPayId = payout.PayinPromptPayIdOverride;
            }

            return ba;
        }

        public async Task<MVPaymentTransaction> CreatePaymentTxByPayInRequestId(string orgId, string paymentRequestId, MPaymentRequest? payload = null)
        {
            repository!.SetCustomOrgId(orgId);
            _paymentRequestRepo!.SetCustomOrgId(orgId);

            var r = new MVPaymentTransaction()
            {
                Status = "OK",
                Description = "Success"
            };

            var pmr = await _paymentRequestRepo.GetPaymentRequestById(paymentRequestId);
            if (pmr == null)
            {
                r.Status = "ERROR_PAYMENT_REQUEST_UNKNOWN";
                r.Description = $"Unable to find payment request with ID=[{paymentRequestId}]";

                return r;
            }

            if (pmr.Status != "Pending")
            {
                r.Status = "ERROR_INVALID_STATUS";
                r.Description = $"Payment request status must be 'Pending' but it is [{pmr.Status}]";

                return r;
            }

            MVPaymentTransaction pmtVm;
            if (pmr.PayinIsPeerToPeer == true)
            {
                //เป็น P2P
                //user ทำการ approve "Pending" payin request ที่เป็น P2P
                pmtVm = await ProcessPeer2PeerPaymentApprove(pmr.OrgId!, pmr);
            }
            else
            {
                //user ทำการ approve "Pending" payin request ที่เป็นแบบ native ธรรมดา

                //เป็นแบบเดิมที่ต้องมี payment confirm ยิงเข้ามา
                var bankAccountId = pmr.PayinBankAccountId!;
                if (bankAccountId == null)
                {
                    r.Status = "ERROR_BANK_ACCOUNT_UNKNOWN";
                    r.Description = $"Missing bank account ID [{bankAccountId}]";

                    return r;
                }

                var paymentNotiLine = new MPaymentNotiLine()
                {
                    PaymentAmount = (decimal) pmr.GeneratedAmount!,
                    MerchantId = pmr.MerchantId,
                    RefId1 = pmr.RefId1,
                    PayinRequestId = pmr.Id.ToString(), //ส่งไปให้เพราะเราจะให้ match กับ pay-in ตัวนี้เลย
                };

                pmtVm = await ProcessLinePaymentTxNotification(pmr.OrgId!, bankAccountId, paymentNotiLine, 0); //ไม่กำหนดช่วงเวลาย้อนหลัง
            }

            if (pmtVm.Status != "OK")
            {
                return pmtVm;
            }

            //ใช้ status = "Approved" แทนการใช้คำว่า "Paid" เพื่อให้รู้ว่าเป็นการทำแบบ manual ขึ้นมาเอง
            _ = await _paymentRequestRepo.ApprovePaymentRequestById(paymentRequestId, payload);

            return pmtVm;
        }

        // Resets status to Pending then reuses CreatePaymentTxByPayInRequestId unchanged; null custody counts as PlatformOwn (x088 convention)
        public async Task<MVPaymentTransaction> ApproveRejectedPayInRequestById(string orgId, string paymentRequestId, bool requireMerchantOwn, MPaymentRequest? payload = null)
        {
            _paymentRequestRepo!.SetCustomOrgId(orgId);

            var r = new MVPaymentTransaction()
            {
                Status = "OK",
                Description = "Success"
            };

            var pmr = await _paymentRequestRepo.GetPaymentRequestById(paymentRequestId);
            if (pmr == null)
            {
                r.Status = "ERROR_PAYMENT_REQUEST_UNKNOWN";
                r.Description = $"Unable to find payment request with ID=[{paymentRequestId}]";

                return r;
            }

            if (pmr.Direction != "PayIn")
            {
                r.Status = "ERROR_INVALID_DIRECTION";
                r.Description = "Only PayIn requests can be re-approved from Rejected";

                return r;
            }

            if (pmr.Status != "Rejected")
            {
                r.Status = "ERROR_INVALID_STATUS";
                r.Description = $"Payment request status must be 'Rejected' to re-approve but it is [{pmr.Status}]";

                return r;
            }

            if (requireMerchantOwn && pmr.PayInBankCustodyType != "MerchantOwn")
            {
                r.Status = "ERROR_NOT_MERCHANT_OWN";
                r.Description = $"This payment request is not MerchantOwn custody type (current=[{pmr.PayInBankCustodyType}]), this action is only allowed from the Merchant app";

                return r;
            }

            if (!requireMerchantOwn && pmr.PayInBankCustodyType == "MerchantOwn")
            {
                r.Status = "ERROR_MERCHANT_OWN_NOT_ALLOWED";
                r.Description = "This payment request is MerchantOwn custody type, this action is only allowed from the Merchant app";

                return r;
            }

            // Point-wallet-topup requests have a linked AccountDoc that was rejected alongside the PayIn
            // request — it must come back to Pending too, or the webhook's re-approve hits INVALID_STATUS
            if (string.Equals(pmr.RefId2, "Point Purchase", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(pmr.RefId1) && ServiceUtils.IsGuidValid(pmr.RefId1))
            {
                await _accountDocService!.ResetAccountDocToPendingByIdAdmin(pmr.RefId1);
            }

            await _paymentRequestRepo.ResetPayInRequestToPendingById(paymentRequestId);

            return await CreatePaymentTxByPayInRequestId(orgId, paymentRequestId, payload);
        }
    }
}
