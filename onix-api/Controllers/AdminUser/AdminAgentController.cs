using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Its.Onix.Api.Services;
using Its.Onix.Api.Models;
using Its.Onix.Api.ViewsModels;
using System.Text.Json;
using Its.Onix.Api.ModelsViews;
using System.Text.RegularExpressions;
using QRCoder;
using System.Globalization;

namespace Its.Onix.Api.Controllers
{
    [Authorize(Policy = "GenericRolePolicy")]
    [ApiController]
    [Route("/admin-api/[controller]")]
    public class AdminAgentController : ControllerBase
    {
        private readonly IAgentService svc;
        private readonly IApiKeyService _apiKeySvc;
        private readonly IPaymentTransactionService _paymentTxSvc;
        private readonly IMerchantService _merchantSvc;

        [ExcludeFromCodeCoverage]
        public AdminAgentController(IAgentService service, IApiKeyService apiKeySvc, IPaymentTransactionService paymentTxSvc, IMerchantService merchantSvc)
        {
            svc = service;
            _apiKeySvc = apiKeySvc;
            _paymentTxSvc = paymentTxSvc;
            _merchantSvc = merchantSvc;
        }


        [ExcludeFromCodeCoverage]
        [HttpGet]
        [Route("org/global/action/GetAgentEndPoints/{agentId}")]
        public async Task<IActionResult> GetAgentEndPoints(string agentId)
        {
            var mvAgent = await svc.GetAgentById("global", agentId);
            if (mvAgent.Status != "OK")
            {
                return Ok(mvAgent);
            }

            var (url1, url2) = svc.GetAgentEndpoints(agentId);

            var result = new MVEndPoint()
            {
                Status = "OK",
                Description = "Success",
                AgentHeartbeatUrl = url1,
                PaymentTxNotiUrl = url2,
            };

            return Ok(result);
        }


        [HttpPost]
        [Route("org/global/action/CreateAgentApiKey/{agentId}")]
        public IActionResult CreateAgentApiKey(string agentId)
        {
            var uuid = Guid.NewGuid();

            var request = new MApiKey()
            {
                KeyType = $"Agent:{agentId}",
                KeyName = $"Agent:{uuid}",
                KeyDescription = "Auto generated key, DO NOT delete!!!",
                Roles = [ "AGENT_CONNECT" ], 
            };

            var apiKey = _apiKeySvc.AddApiKey("global", request);
            return Ok(apiKey);
        }

        [HttpGet]
        [Route("org/global/action/GetAgentApiKeys/{agentId}")]
        public async Task<IActionResult> GetAgentApiKeys(string agentId)
        {
            var request = new VMApiKey()
            {
                KeyType = $"Agent:{agentId}",
            };

            var keys = await _apiKeySvc.GetApiKeys("global", request);

            return Ok(keys);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/{orgId}/action/AddLineApiAgent")]
        public async Task<IActionResult> AddLineApiAgent(string orgId, [FromBody] MAgent request)
        {
            var result = await svc.AddLineApiAgent(orgId, request);
            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/global/action/EnableLineApiAgentById/{agentId}")]
        public async Task<IActionResult> EnableLineApiAgentById(string agentId)
        {
            var result = await svc.EnableLineApiAgentById("global", agentId);
            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/global/action/DisableLineApiAgentById/{agentId}")]
        public async Task<IActionResult> DisableLineApiAgentById(string agentId)
        {
            var result = await svc.DisableLineApiAgentById("global", agentId);
            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/global/action/RestartLineApiAgentById/{agentId}")]
        public async Task<IActionResult> RestartLineApiAgentById(string agentId)
        {
            var result = await svc.RestartLineApiAgentById("global", agentId);
            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/global/action/ReloadLineApiAgentById/{agentId}")]
        public async Task<IActionResult> ReloadLineApiAgentById(string agentId)
        {
            var result = await svc.ReloadLineApiAgentById("global", agentId);
            return Ok(result);
        }

        [HttpGet]
        [Route("org/global/action/GetLineApiAgentStatus/{agentId}")]
        public async Task<IActionResult> GetLineApiAgentStatus(string agentId)
        {
            var baseUrl = GetLineAgentBaseUrl(agentId);
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
                http.DefaultRequestHeaders.Authorization = GetLineAgentAuth(agentId);
                var response = await http.GetAsync($"{baseUrl}/status");
                var body = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode)
                    return Ok(new { ok = false, podStatus = "Offline", agentId, raw = body });

                var doc = JsonDocument.Parse(body);
                var ok = doc.RootElement.TryGetProperty("ok", out var okEl) && okEl.GetBoolean();
                string? login = null;
                if (doc.RootElement.TryGetProperty("login", out var loginEl))
                {
                    if (loginEl.ValueKind == JsonValueKind.String)
                        login = loginEl.GetString();
                    else if (loginEl.ValueKind == JsonValueKind.Object && loginEl.TryGetProperty("state", out var stateEl))
                        login = stateEl.GetString();
                }
                return Ok(new { ok, podStatus = ok ? "Running" : "Offline", login, agentId, raw = body });
            }
            catch
            {
                return Ok(new { ok = false, podStatus = "Offline", agentId, raw = (string?)null });
            }
        }

        [HttpGet]
        [Route("org/global/action/GetLineApiAgentLoginQR/{agentId}")]
        public async Task<IActionResult> GetLineApiAgentLoginQR(string agentId)
        {
            var baseUrl = GetLineAgentBaseUrl(agentId);
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                http.DefaultRequestHeaders.Authorization = GetLineAgentAuth(agentId);
                var response = await http.PostAsync($"{baseUrl}/login/qr", null);
                var body = await response.Content.ReadAsStringAsync();
                return Content(body, "application/json");
            }
            catch (Exception ex)
            {
                return Ok(new { ok = false, error = ex.Message });
            }
        }

        [HttpGet]
        [Route("org/global/action/GetLineApiAgentLoginStatus/{agentId}")]
        public async Task<IActionResult> GetLineApiAgentLoginStatus(string agentId)
        {
            var baseUrl = GetLineAgentBaseUrl(agentId);
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
                http.DefaultRequestHeaders.Authorization = GetLineAgentAuth(agentId);
                var response = await http.GetAsync($"{baseUrl}/login/status");
                var body = await response.Content.ReadAsStringAsync();
                return Content(body, "application/json");
            }
            catch (Exception ex)
            {
                return Ok(new { ok = false, error = ex.Message });
            }
        }

        private static string GetLineAgentBaseUrl(string agentId)
        {
            var clean = agentId.Replace("-", "");
            var prefix = clean.Length >= 8 ? clean[..8].ToLower() : clean.ToLower();
            return $"http://line-agent-{prefix}";
        }

        private static System.Net.Http.Headers.AuthenticationHeaderValue GetLineAgentAuth(string agentId)
        {
            var credentials = Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes($"api:{agentId}"));
            return new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", credentials);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/global/action/AddAgent")]
        public async Task<IActionResult> AddAgent([FromBody] MAgent request)
        {
            var result = await svc.AddAgentSimple("global", request);
            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpDelete]
        [Route("org/global/action/DeleteAgentById/{agentId}")]
        public async Task<IActionResult> DeleteAgentById(string agentId)
        {
            var result = await svc.DeleteAgentById("global", agentId);
            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpGet]
        [Route("org/global/action/GetAgentById/{agentId}")]
        public async Task<IActionResult> GetAgentById(string agentId)
        {
            var result = await svc.GetAgentById("global", agentId);
            return Ok(result);
        }

        [ExcludeFromCodeCoverage]
        [HttpPost]
        [Route("org/global/action/UpdateAgentById/{agentId}")]
        public async Task<IActionResult> UpdateAgentById(string agentId, [FromBody] MAgent request)
        {
            var result = await svc.UpdateAgentById("global", agentId, request);
            return Ok(result);
        }

        [HttpPost]
        [Route("org/global/action/GetAgents")]
        public async Task<IActionResult> GetAgents([FromBody] VMAgent request)
        {
            var result = await svc.GetAgents("global", request);
            return Ok(result);
        }

        [HttpPost]
        [Route("org/global/action/GetAgentCount")]
        public async Task<IActionResult> GetAgentCount([FromBody] VMAgent request)
        {
            var result = await svc.GetAgentCount("global", request);
            return Ok(result);
        }

        [HttpGet]
        [Route("org/global/action/GetAgentEventById/{agentEventId}")]
        public async Task<IActionResult> GetAgentEvents(string agentEventId)
        {
            var result = await svc.GetAgentEventById("global", agentEventId);
            return Ok(result);
        }

        [HttpPost]
        [Route("org/global/action/GetAgentEvents/{agentId}")]
        public async Task<IActionResult> GetAgentEvents(string agentId, [FromBody] VMAgentEvent request)
        {
            request.AgentId = agentId;
            var result = await svc.GetAgentEvents("global", request);
            return Ok(result);
        }

        [HttpPost]
        [Route("org/global/action/GetAgentEventCount/{agentId}")]
        public async Task<IActionResult> GetAgentEventCount(string agentId, [FromBody] VMAgentEvent request)
        {
            request.AgentId = agentId;
            var result = await svc.GetAgentEventCount("global", request);
            return Ok(result);
        }

        [HttpPost]
        [Route("org/global/action/GetAgentEventTimeSeries/{agentId}")]
        public async Task<IActionResult> GetAgentEventTimeSeries(string agentId, [FromBody] VMAgentEvent request)
        {
            request.AgentId = agentId;
            var result = await svc.GetAgentEventTimeSeries("global", request);
            return Ok(result);
        }

        [HttpPost]
        [Route("org/global/action/NotifyHeartbeat/{agentId}")]
        public async Task<IActionResult> NotifyHeartbeat(string agentId, Dictionary<string, object> body)
        {
            var eventJson = JsonSerializer.Serialize(body);
            var metaData = string.Join(",", GetMetaData(body));
            var errorCnt = GetErrorCount(body);

            var evt = new MAgentEvent()
            {
                AgentId = agentId,
                EventType = "Heartbeat",
                RawData = eventJson,
                Channel = "APP",
                Tags = metaData,
                ErrorCount = errorCnt,
                Status = "OK",
                StatusDesc = "Success",
            };

            // event ต้องผูกกับ OrgId ของ agent ตัวจริง — อาจเป็นของ merchant เอง ไม่ใช่ "global" เสมอไป
            var mvAgent = await svc.GetAgentById("global", agentId);
            var agentOrgId = mvAgent.Agent?.OrgId ?? "global";

            var result = await svc.AddAgentEvent(agentOrgId, evt);
            return Ok(result);
        }

        private static List<string?> GetMetaData(Dictionary<string, object> body)
        {
            var bd = body;
            if (body.TryGetValue("rawDataObj", out object? value) && (value is JsonElement element))
            {
                //ตรงนี้เป็นของเดิม ที่ตัว android app ส่งข้อมูลมาผิดอยู่
                //bd = (Dictionary<string, object>) value;
                bd = JsonSerializer.Deserialize<Dictionary<string, object>>(element)!;
            }

            //Line
            bd.TryGetValue("title", out var titleObj);
            bd.TryGetValue("sourceLabel", out var sourceLabelObj);
            bd.TryGetValue("bankTx", out var bankTx);

            //Heartbeat
            bd.TryGetValue("AppVersion", out var appVersionObj);
            bd.TryGetValue("Model", out var modelObj);

            var title = titleObj?.ToString();
            var sourceLabel = sourceLabelObj?.ToString();
            var appVersion = appVersionObj?.ToString();
            var model = modelObj?.ToString();

            var evtType = "";
            var srcAccName = "";
            var acmount = "";
            if (bankTx is JsonElement bankTxElement)
            {
                var bankTxObj = JsonSerializer.Deserialize<Dictionary<string, object>>(
                    bankTxElement.GetRawText());

                evtType = bankTxObj?.GetValueOrDefault("eventType")?.ToString() ?? "";
                srcAccName = bankTxObj?.GetValueOrDefault("sourceAccountName")?.ToString();
                if (!string.IsNullOrEmpty(srcAccName))
                {
                    srcAccName = $"src={bankTxObj?.GetValueOrDefault("sourceAccountName")}";
                }

                acmount = bankTxObj?.GetValueOrDefault("amount")?.ToString() ?? "";
            }

            List<string?> arr = [title, appVersion, model, evtType, srcAccName, acmount];
            arr = [.. arr.Where(x => !string.IsNullOrWhiteSpace(x))];

            return arr;
        }


        private static int GetErrorCount(Dictionary<string, object> body)
        {
            var bd = body;

            //Heartbeat
            if (!bd.TryGetValue("crashes", out var errorObjArr) || errorObjArr == null)
            {
                return 0;
            }

            var errorCnt = errorObjArr switch
            {
                List<object> arr => arr.Count,
                object[] arr => arr.Length,
                JsonElement json when json.ValueKind == JsonValueKind.Array
                    => json.GetArrayLength(),
                _ => 0
            };

            return errorCnt;
        }

        private string GetChannel(Dictionary<string, object> body)
        {
            var bd = body;
            if (body.TryGetValue("rawDataObj", out object? value) && (value is JsonElement element))
            {
                //ตรงนี้เป็นของเดิม ที่ตัว android app ส่งข้อมูลมาผิดอยู่
                //bd = (Dictionary<string, object>) value;
                bd = JsonSerializer.Deserialize<Dictionary<string, object>>(element)!;
            }

            bd.TryGetValue("sourceLabel", out var sourceLabelObj);
            var sourceLabel = sourceLabelObj?.ToString();

            if (!string.IsNullOrEmpty(sourceLabel))
            {
                //เฉพาะ LINE จะมี field นี้
                return sourceLabel;
            }

            //TODO : Check เพิ่มเติมถ้าเป็น SMS

            return "SMS";
        }

        private static MPaymentNotiLine? GetPaymentNoti(Dictionary<string, object> body, string channel)
        {
            var bd = body;
            if (body.TryGetValue("rawDataObj", out object? value) && (value is JsonElement element))
            {
                //ตรงนี้เป็นของเดิม ที่ตัว android app ส่งข้อมูลมาผิดอยู่
                //bd = (Dictionary<string, object>) value;
                bd = JsonSerializer.Deserialize<Dictionary<string, object>>(element)!;
            }

            var pmt = new MPaymentNotiLine()
            {
                TxType = "PayIn",
                RemainAmount = 0,
                SourceBankAccountNo = "",
                MerchantId = null,
                OriginalData = body,
            };

            pmt.OriginalData.Add("sourceApi", "AdminAgentController.NotifyLineMessage");

            if (channel == "LINE")
            {
                var title = bd["title"].ToString();
                var text = bd["text"].ToString();

                bd.TryGetValue("bankTx", out var bankTx);
                Dictionary<string, object>? bankTxObj = null;
                if (bankTx is JsonElement bankTxElement)
                {
                    bankTxObj = JsonSerializer.Deserialize<Dictionary<string, object>>(bankTxElement.GetRawText());
                }

                if ((title == "Krungthai Connext") && !string.IsNullOrEmpty(text))
                {
                    pmt.DestinationBankCode = "KTB";
                    if (bankTxObj != null)
                    {
                        //มาจาก notification การโอนเงินผ่านทาง Line API agent
                        var evt = bankTxObj.TryGetValue("eventType", out var eventType) == true ? eventType?.ToString() : null;
                        if (evt == "tx_in")
                        {
                            decimal.TryParse(bankTxObj["amount"].ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal amt);
                            pmt.PaymentAmount = amt;
                            pmt.DestinationAccountNo = bankTxObj["destinationAccount"].ToString();
                        }
                        else
                        {
                            return null;
                        }
                    }
                    else
                    {
                        var match = Regex.Match(
                            text,
                            @"เงินเข้า:\s*(?<amount>[\d,]+\.\d{2})\s*บาท\s*เข้าบัญชี\s*(?<account>[A-Z0-9]+)"
                        );

                        if (match.Success)
                        {
                            var amount = decimal.Parse(match.Groups["amount"].Value);
                            var account = match.Groups["account"].Value;

                            pmt.PaymentAmount = amount;
                            pmt.DestinationAccountNo = account;
                        }
                        else
                        {
                            return null;
                        }
                    }
                }
                else if ((title == "SCB Connect") && !string.IsNullOrEmpty(text))
                {
                    pmt.DestinationBankCode = "SCB";

                    if (bankTxObj != null)
                    {
                        //มาจาก notification การโอนเงินผ่านทาง Line API agent
                        var evt = bankTxObj["eventType"].ToString();
                        if (evt == "tx_in")
                        {
                            decimal.TryParse(bankTxObj["amount"].ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal amt);
                            pmt.PaymentAmount = amt;
                            pmt.DestinationAccountNo = bankTxObj["destinationAccount"].ToString();
                        }
                        else
                        {
                            return null;
                        }
                    }
                    else
                    {
                        var match = Regex.Match(
                            text,
                            @"รายการเงินเข้า\s*(?<amount>[\d,]+\.\d{2})\s*บาท\s*เข้าบัญชี\s*(?<account>[A-Z0-9-]+)"
                        );

                        if (match.Success)
                        {
                            var amount = decimal.Parse(match.Groups["amount"].Value);
                            var account = match.Groups["account"].Value;

                            pmt.PaymentAmount = amount;
                            pmt.DestinationAccountNo = account;
                        }
                        else
                        {
                            return null;
                        }   
                    }
                }
                else if ((title == "GSB NOW") && !string.IsNullOrEmpty(text))
                {
                    pmt.DestinationBankCode = "GSB";

                    if (bankTxObj != null)
                    {
                        //มาจาก notification การโอนเงินผ่านทาง Line API agent
                        var evt = bankTxObj["eventType"].ToString();
                        if (evt == "tx_in")
                        {
                            decimal.TryParse(bankTxObj["amount"].ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal amt);
                            pmt.PaymentAmount = amt;
                            pmt.DestinationAccountNo = bankTxObj["destinationAccount"].ToString();
                        }
                        else
                        {
                            return null;
                        }
                    }
                    else
                    {
                        //Android app
                        var match = Regex.Match(
                            text,
                            @"รายการเงินเข้า\s*(?<amount>[\d,]+\.\d{2})\s*บาท\s*เข้าบัญชี\s*(?<account>[A-Z0-9-]+)"
                        );

                        if (match.Success)
                        {
                            var amount = decimal.Parse(match.Groups["amount"].Value);
                            var account = match.Groups["account"].Value;

                            pmt.PaymentAmount = amount;
                            pmt.DestinationAccountNo = account;
                        }
                        else
                        {
                            return null;
                        }   
                    }
                }
                else if ((title == "LINE BK Alerts") && !string.IsNullOrEmpty(text))
                {
                    pmt.DestinationBankCode = "LINEBK";

                    if (bankTxObj != null)
                    {
                        //มาจาก notification การโอนเงินผ่านทาง Line API agent
                        var evt = bankTxObj["eventType"].ToString();
                        if (evt == "tx_in")
                        {
                            decimal.TryParse(bankTxObj["amount"].ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal amt);
                            pmt.PaymentAmount = amt;
                            pmt.DestinationAccountNo = bankTxObj["destinationAccount"].ToString();
                        }
                        else
                        {
                            return null;
                        }
                    }
                    else
                    {
                        //Android app
                        return null;
                    }
                }
                else if ((title == "KBank Live") && !string.IsNullOrEmpty(text))
                {
                    pmt.DestinationBankCode = "KBANK";

                    if (bankTxObj != null)
                    {
                        //มาจาก notification การโอนเงินผ่านทาง Line API agent
                        var evt = bankTxObj["eventType"].ToString();
                        if (evt == "tx_in")
                        {
                            decimal.TryParse(bankTxObj["amount"].ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal amt);
                            pmt.PaymentAmount = amt;
                            pmt.DestinationAccountNo = bankTxObj["destinationAccount"].ToString();
                        }
                        else
                        {
                            return null;
                        }
                    }
                    else
                    {
                        //Android app
                        return null;
                    }
                }
            }

            return pmt;
        }

        private async Task<MVBankAccount> GetBankAccount(MPaymentNotiLine lineNoti, string agentId)
        {
            var r = new MVBankAccount()
            {
                Status = "OK",
                Description = "Success",
            };

            if (lineNoti == null)
            {
                r.Status = "BANKCODE_NOT_FOUND";
                r.Description = $"Unable to find bank code!!!";
                return r;
            }

            var bankCode = lineNoti.DestinationBankCode;
            var mvAgent = await svc.GetAgentById("global", agentId);
            var agent = mvAgent.Agent!;
//Console.WriteLine($"DEBUG_1 : agentId=[{agentId}], IsNull=[{agent is null}]");
            if (agent == null)
            {
                r.Status = "UNKNOWN_AGENT_ID";
                r.Description = $"Unable to find agent ID=[{agentId}]";
                return r;
            }

            var bankAccounts = agent.BankAccountsSelectedObj;
            MBankAccount? selectedBankAccount = null;

            foreach (var ba in bankAccounts)
            {
                if (ba.BankCode == bankCode)
                {
                    selectedBankAccount = ba;
                    break;
                }
            }

            if (selectedBankAccount == null)
            {
                //หาตัว match ไม่เจอที่ ธนาคารเดียวกัน
                r.Status = "BANK_NOT_FOUND";
                r.Description = $"Unable to find bank account with bank code [{bankCode}]";
                return r;
            }

            r.BankAccount = selectedBankAccount;
            return r;
        }

        [HttpPost]
        [Route("org/global/action/NotifyLineMessage/{agentId}")]
        public async Task<IActionResult> NotifyLineMessage(string agentId, Dictionary<string, object> body)
        {
            Dictionary<string, object> wrapData = [];

            var metaData = string.Join(",", GetMetaData(body));
            var channel = GetChannel(body);

            var pmtLineNoti = GetPaymentNoti(body, channel);
            var mvBa = await GetBankAccount(pmtLineNoti!, agentId);
            var ba = mvBa.BankAccount;

            // event ต้องผูกกับ OrgId ของ agent ตัวจริง — อาจเป็นของ merchant เอง ไม่ใช่ "global" เสมอไป
            var mvAgent = await svc.GetAgentById("global", agentId);
            var agentOrgId = mvAgent.Agent?.OrgId ?? "global";

            string? merchantId = null;
            if (agentOrgId != "global")
            {
                //Get merchantId from OrgId
                var mvMerchant = await _merchantSvc.GetMerchantByCode("global", agentOrgId);
                merchantId = mvMerchant.Merchant?.Id.ToString() ?? "";
            }

            pmtLineNoti!.AgentOrgId = agentOrgId;
            pmtLineNoti!.MerchantId = merchantId;

            wrapData.Add("InputData", body);
            wrapData.Add("PaymentNoti", pmtLineNoti!);
            wrapData.Add("BankAccount", mvBa.BankAccount!);

            var eventJson = JsonSerializer.Serialize(wrapData);

            List<string> items = [];
            if (pmtLineNoti == null)
            {
                items.Add("UNKNOWN_EVENT");
            }

            if (ba == null)
            {
                items.Add(mvBa.Status!);
            }
            
            string status = string.Join(",", items);


            var evt = new MAgentEvent()
            {
                AgentId = agentId,
                EventType = "PaymentTx",
                RawData = eventJson,
                Tags = metaData,
                Channel = channel,
                ErrorCount = 0,
                //PaymentNoti = pmtLineNoti,
                //BankAccount = mvBa.BankAccount!,

                Status = status,
                StatusDesc = status,
            };

            if ((ba != null) && (pmtLineNoti != null))
            {
                var bankAccountId = ba.Id.ToString()!;
                var mvTx = await _paymentTxSvc.ProcessLinePaymentTxNotification("global", bankAccountId, pmtLineNoti!, 1);

                evt.Status = mvTx.Status;
                evt.StatusDesc = mvTx.Description;
            }

            var result = await svc.AddAgentEvent(agentOrgId, evt);

            return Ok(result);
        }
    }
}
