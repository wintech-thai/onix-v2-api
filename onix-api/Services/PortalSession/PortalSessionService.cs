using Its.Onix.Api.Models;
using Its.Onix.Api.ModelsViews;
using Its.Onix.Api.ViewsModels;
using Its.Onix.Api.Database.Repositories;
using Its.Onix.Api.Utils;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using System.IdentityModel.Tokens.Jwt;

namespace Its.Onix.Api.Services
{
    public class PortalSessionService : BaseService, IPortalSessionService
    {
        private readonly IPortalSessionRepository? repository = null;
        private readonly IPortalPageService _portalPageService;
        private readonly IPortalRealmService _portalRealmService;
        private readonly IRedisHelper _redis;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IJobService _jobService;

        public PortalSessionService(
            IPortalSessionRepository repo,
            IPortalPageService portalPageService,
            IPortalRealmService portalRealmService,
            IRedisHelper redis,
            IHttpClientFactory httpClientFactory,
            IJobService jobService) : base()
        {
            repository = repo;
            _portalPageService = portalPageService;
            _portalRealmService = portalRealmService;
            _redis = redis;
            _httpClientFactory = httpClientFactory;
            _jobService = jobService;
        }

        //ดึงชื่อ realm ของ portal page มาตอน add session (ไม่มี realm ผูกไว้ก็ให้ null ไปเลย)
        private async Task<string?> GetRealmNameForSession(string orgId, Guid? realmId)
        {
            if (realmId == null) return null;

            var realmResult = await _portalRealmService.GetRealmById(orgId, realmId.ToString()!);
            return realmResult.Realm?.RealmName;
        }

        public async Task<MVPortalSession> GetPortalSessions(string orgId, VMPortalSession param)
        {
            var r = new MVPortalSession() { Status = "OK", Description = "Success" };

            repository!.SetCustomOrgId(orgId);
            var result = await repository!.GetPortalSessions(param);

            //กัน data ข้าม tenant โผล่ (ข้ามเช็คถ้าเรียกแบบ global)
            if (orgId != "global")
            {
                var mismatch = result.FirstOrDefault(x => x.OrgId != orgId);
                if (mismatch != null)
                {
                    r.Status = "ERROR_DATA_NOT_OWN_BY_ORG_ID";
                    r.Description = $"Portal Session ID [{mismatch.PortalSessionId}] not owned by org [{orgId}] --> [{mismatch.OrgId}]";
                    return await Task.FromResult(r);
                }
            }

            r.PortalSessions = result;
            return await Task.FromResult(r);
        }

        public Task<int> GetPortalSessionCount(string orgId, VMPortalSession param)
        {
            repository!.SetCustomOrgId(orgId);
            return repository!.GetPortalSessionCount(param);
        }

        public Task<List<VMPortalSessionDailyStat>> GetPortalSessionDailyStats(string orgId, VMPortalSession param)
        {
            repository!.SetCustomOrgId(orgId);
            return repository!.GetPortalSessionDailyStats(param);
        }

        public async Task<MVPortalSession> GetPortalSessionById(string orgId, string portalSessionId)
        {
            var r = new MVPortalSession() { Status = "OK", Description = "Success" };

            repository!.SetCustomOrgId(orgId);
            var result = await repository!.GetPortalSessionById(portalSessionId);

            if (result == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Portal Session ID [{portalSessionId}] not found";
                return r;
            }

            if (orgId != "global" && result.OrgId != orgId)
            {
                r.Status = "ERROR_DATA_NOT_OWN_BY_ORG_ID";
                r.Description = $"Portal Session ID [{portalSessionId}] not owned by org [{orgId}] --> [{result.OrgId}]";
                return r;
            }

            r.PortalSession = result;
            return r;
        }

        public async Task<MVPortalSession> UpdatePortalSessionStatusById(string orgId, string portalSessionId, string status, string? statusDesc)
        {
            var r = new MVPortalSession() { Status = "OK", Description = "Success" };

            repository!.SetCustomOrgId(orgId);
            var result = await repository!.UpdatePortalSessionStatusById(portalSessionId, status, statusDesc);

            if (result == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Portal Session ID [{portalSessionId}] not found";
                return r;
            }

            r.PortalSession = result;
            return r;
        }

        public async Task<MVPortalSession> RejectPortalSession(string orgId, string portalSessionId, string? reason)
        {
            var r = new MVPortalSession() { Status = "OK", Description = "Success" };

            var trimmedReason = reason?.Trim();
            if (string.IsNullOrEmpty(trimmedReason))
            {
                r.Status = "REASON_REQUIRED";
                r.Description = "Rejection reason is required";
                return r;
            }

            repository!.SetCustomOrgId(orgId);
            var existing = await repository!.GetPortalSessionById(portalSessionId);

            if (existing == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Portal Session ID [{portalSessionId}] not found";
                return r;
            }

            if (existing.Status != "Pending")
            {
                r.Status = "NOT_EDITABLE";
                r.Description = $"Portal session is already [{existing.Status}] and cannot be rejected";
                return r;
            }

            var updated = await repository!.RejectPortalSessionById(portalSessionId, trimmedReason);

            r.PortalSession = updated;
            return r;
        }

        //ใช้โดย portal-session-cleanup.rb เท่านั้น เช็ค ExpiredDate เอง
        public async Task<MVPortalSession> RejectExpiredPendingPortalSessionById(string orgId, string portalSessionId)
        {
            var r = new MVPortalSession() { Status = "OK", Description = "Success" };

            repository!.SetCustomOrgId(orgId);
            var existing = await repository!.GetPortalSessionById(portalSessionId);

            if (existing == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Portal Session ID [{portalSessionId}] not found";
                return r;
            }

            if (existing.Status != "Pending")
            {
                r.Status = "NOT_EDITABLE";
                r.Description = $"Portal session is already [{existing.Status}] and cannot be rejected";
                return r;
            }

            if (existing.ExpiredDate == null || DateTime.Compare(DateTime.UtcNow, existing.ExpiredDate.Value) < 0)
            {
                r.Status = "NOT_EXPIRED_YET";
                r.Description = $"Portal Session ID [{portalSessionId}] has not expired yet";
                return r;
            }

            var reason = "This 'Pending' portal session has expired and will be automatically rejected by the system!!!";
            var updated = await repository!.RejectPortalSessionById(portalSessionId, reason);

            //Noti channel ของ please-access เป็น global ops ไม่ใช่ per-tenant
            _jobService.CreatePortalSessionRejectedJob("global", updated!, reason);

            r.PortalSession = updated;
            return r;
        }

        //apiKeyId เช็คแค่ว่าเป็นของ portal page นี้ ไม่ใช่ portal page อื่นในองค์กรเดียวกัน
        public async Task<MVPortalSession> AddPortalSession(string orgId, string? code, string? apiKeyId, Dictionary<string, string> parameters)
        {
            var r = new MVPortalSession() { Status = "OK", Description = "Success" };

            //resolve portal page ตาม code หรือ default ถ้าไม่ระบุ
            MPortalPage? portalPage = !string.IsNullOrEmpty(code)
                ? await _portalPageService.GetPortalPageByCodeForPublic(orgId, code)
                : await _portalPageService.GetDefaultPortalPageForPublic(orgId);

            repository!.SetCustomOrgId(orgId);
            parameters.TryGetValue("mac", out var macAddress);

            if (portalPage == null)
            {
                var failedSession = new MPortalSession()
                {
                    PortalPageCode = code ?? "",
                    MacAddress = macAddress ?? "",
                    ParametersJson = JsonSerializer.Serialize(parameters),
                    Status = "Failed",
                    StatusDesc = $"ERROR_PORTAL_PAGE_NOT_FOUND - Portal page not found for code [{code}] in org [{orgId}]",
                };
                var savedFailed = await repository!.AddPortalSession(failedSession);

                r.PortalSession = savedFailed;
                return r;
            }

            var realmName = await GetRealmNameForSession(orgId, portalPage.RealmId);

            if (string.IsNullOrWhiteSpace(macAddress))
            {
                var noMacSession = new MPortalSession()
                {
                    PortalPageCode = portalPage.Code,
                    AuthMethod = portalPage.AuthMethod,
                    RealmName = realmName,
                    MacAddress = "",
                    ParametersJson = JsonSerializer.Serialize(parameters),
                    Status = "Failed",
                    StatusDesc = "ERROR_MISSING_MAC - MAC address parameter (\"mac\") was not provided",
                };
                var savedNoMac = await repository!.AddPortalSession(noMacSession);

                r.PortalPage = portalPage;
                r.PortalSession = savedNoMac;
                return r;
            }

            if (portalPage.IsEnabled != true)
            {
                var disabledSession = new MPortalSession()
                {
                    PortalPageCode = portalPage.Code,
                    AuthMethod = portalPage.AuthMethod,
                    RealmName = realmName,
                    MacAddress = macAddress ?? "",
                    ParametersJson = JsonSerializer.Serialize(parameters),
                    Status = "Failed",
                    StatusDesc = "ERROR_PORTAL_PAGE_DISABLED - Portal page is disabled",
                };
                var savedDisabled = await repository!.AddPortalSession(disabledSession);

                r.PortalPage = portalPage;
                r.PortalSession = savedDisabled;
                return r;
            }

            var keyStatus = "OK";
            var keyDesc = "Success";

            if (portalPage.ApiKeyId == null || !string.Equals(apiKeyId, portalPage.ApiKeyId.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                keyStatus = "ERROR_API_KEY_NOT_OWN_BY_PORTAL_PAGE";
                keyDesc = "API key does not belong to this portal page";
            }

            var newSession = new MPortalSession()
            {
                PortalPageCode = portalPage.Code,
                AuthMethod = portalPage.AuthMethod,
                RealmName = realmName,
                MacAddress = macAddress ?? "",
                ParametersJson = JsonSerializer.Serialize(parameters),
                Status = keyStatus == "OK" ? "Pending" : "Failed",
                StatusDesc = keyStatus == "OK" ? null : $"{keyStatus} - {keyDesc}",
                ExpiredDate = keyStatus == "OK" ? DateTime.UtcNow.AddMinutes(portalPage.ExpireMinute ?? 60) : null,
            };

            var saved = await repository!.AddPortalSession(newSession);

            //cache parameter ไว้ให้ internal page (public) อ่านตอน render โดยไม่ต้องแตะ DB
            if (keyStatus == "OK" && saved?.PortalSessionId != null)
            {
                await _redis.SetObjectAsync(
                    CacheHelper.CreatePortalSessionParamsKey(orgId, saved.PortalSessionId.ToString()!),
                    parameters,
                    TimeSpan.FromMinutes((portalPage.ExpireMinute ?? 60) + 15));
            }

            r.PortalPage = portalPage;
            r.PortalSession = saved;
            return r;
        }

        //คำนวณ URL ที่จะ redirect กลับไปหลัง login สำเร็จ - Direct ใช้ค่าตรงๆ, Parameter อ่านจาก parameter ที่ Mikrotik ส่งมาตอน add session
        private static string? ResolveRedirectUrl(MPortalPage page, string? parametersJson)
        {
            if (string.IsNullOrEmpty(page.RedirectUrlValue)) return null;

            if (page.RedirectUrlMode == "Parameter")
            {
                try
                {
                    var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(parametersJson ?? "{}");
                    return parsed != null && parsed.TryGetValue(page.RedirectUrlValue, out var v) ? v : null;
                }
                catch
                {
                    return null;
                }
            }

            return page.RedirectUrlValue;
        }

        //URL ของ internal page (public) ใช้ OTP แทน
        private static string BuildInternalPageUrl(string domain, string otp) =>
            $"https://{domain.Trim().TrimEnd('/')}/public-api/PortalPageRedirect/action/Render?otp={Uri.EscapeDataString(otp)}";

        //มี RedirectHtmlTemplate ให้ไปทาง internal page, ไม่งั้น fallback ไป ResolveRedirectUrl เดิม
        private async Task<string?> ComputeRedirectUrl(MPortalPage page, string orgId, string portalSessionId, string? parametersJson, string? domain)
        {
            if (!string.IsNullOrEmpty(page.RedirectHtmlTemplate) && !string.IsNullOrWhiteSpace(domain))
            {
                var otp = GenerateOtp();
                await _redis.SetAsync(CacheHelper.CreatePortalPageRedirectOtpKey(otp), portalSessionId, TimeSpan.FromMinutes(10));
                return BuildInternalPageUrl(domain, otp);
            }

            return ResolveRedirectUrl(page, parametersJson);
        }

        //เรียกจากหน้า login portal (Native) ตอนผู้ใช้กรอก user/password
        public async Task<MVPortalSession> VerifyNativeLogin(string orgId, string portalSessionId, string userName, string password, string? domain = null)
        {
            var r = new MVPortalSession() { Status = "OK", Description = "Success" };

            repository!.SetCustomOrgId(orgId);
            var session = await repository!.GetPortalSessionById(portalSessionId);

            if (session == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Portal Session ID [{portalSessionId}] not found";
                return r;
            }

            var page = !string.IsNullOrEmpty(session.PortalPageCode)
                ? await _portalPageService.GetPortalPageByCodeForPublic(orgId, session.PortalPageCode)
                : null;

            if (page == null || page.RealmId == null)
            {
                var failDesc = "Portal page or realm not configured for this session";
                await repository!.UpdatePortalSessionStatusById(portalSessionId, "Failed", failDesc, userName);

                r.Status = "ERROR_NO_REALM_CONFIGURED";
                r.Description = failDesc;
                return r;
            }

            var loginResult = await _portalRealmService.VerifyRealmUserLogin(orgId, page.RealmId.ToString()!, userName, password);

            if (loginResult.Status != "OK")
            {
                var updatedFailed = await repository!.UpdatePortalSessionStatusById(portalSessionId, "Failed", loginResult.Description, userName);

                r.Status = loginResult.Status;
                r.Description = loginResult.Description;
                r.PortalSession = updatedFailed;
                return r;
            }

            var redirectUrl = await ComputeRedirectUrl(page, orgId, portalSessionId, session.ParametersJson, domain);
            var updatedSession = await repository!.UpdatePortalSessionStatusById(portalSessionId, "Authorized", null, userName);

            r.PortalSession = updatedSession;
            r.RedirectUrl = redirectUrl;
            return r;
        }

        private const string OtpChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

        private static string GenerateOtp(int length = 16)
        {
            var bytes = RandomNumberGenerator.GetBytes(length);
            var sb = new StringBuilder(length);
            foreach (var b in bytes) sb.Append(OtpChars[b % OtpChars.Length]);
            return sb.ToString();
        }

        private static string GenerateNonce() =>
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

        //path คงที่ ไม่อิง org จริง (ตรงกับที่ลงทะเบียนไว้ใน Google Console แล้ว) - org จริงส่งผ่าน state แทน
        private const string GoogleCallbackPathOrgPlaceholder = "dev-hubs.com";

        //ต่อ Google callback URL ให้ตรงกับหน้า realm
        private static string BuildGoogleCallbackUrl(string domain) =>
            $"https://{domain.Trim().TrimEnd('/')}/api/OauthCallback/org/{GoogleCallbackPathOrgPlaceholder}/action/GoogleCallback";

        //กดปุ่ม "Login with Google"
        public async Task<MVPortalSession> InitiateGoogleLogin(string orgId, string portalSessionId, string domain)
        {
            var r = new MVPortalSession() { Status = "OK", Description = "Success" };

            if (string.IsNullOrWhiteSpace(domain))
            {
                r.Status = "ERROR_VALIDATION_DOMAIN";
                r.Description = "domain is required";
                return r;
            }

            var redirectUri = BuildGoogleCallbackUrl(domain);

            repository!.SetCustomOrgId(orgId);
            var session = await repository!.GetPortalSessionById(portalSessionId);

            if (session == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Portal Session ID [{portalSessionId}] not found";
                return r;
            }

            var page = !string.IsNullOrEmpty(session.PortalPageCode)
                ? await _portalPageService.GetPortalPageByCodeForPublic(orgId, session.PortalPageCode)
                : null;

            if (page == null || page.RealmId == null)
            {
                var failDesc = "Portal page or realm not configured for this session";
                await repository!.UpdatePortalSessionStatusById(portalSessionId, "Failed", failDesc);

                r.Status = "ERROR_NO_REALM_CONFIGURED";
                r.Description = failDesc;
                return r;
            }

            var realmResult = await _portalRealmService.GetRealmById(orgId, page.RealmId.ToString()!);
            var realm = realmResult.Realm;

            if (realm == null || realm.AuthType != "Google" || string.IsNullOrEmpty(realm.GoogleClientId) || string.IsNullOrEmpty(realm.GoogleClientSecret))
            {
                var failDesc = "Realm is not configured for Google authentication";
                await repository!.UpdatePortalSessionStatusById(portalSessionId, "Failed", failDesc);

                r.Status = "ERROR_REALM_NOT_GOOGLE";
                r.Description = failDesc;
                return r;
            }

            var otp = GenerateOtp();
            var nonce = GenerateNonce();

            var oauthState = new MVGoogleOAuthState
            {
                OrgId = orgId,
                PortalSessionId = portalSessionId,
                ClientId = realm.GoogleClientId,
                ClientSecret = realm.GoogleClientSecret,
                RedirectUri = redirectUri,
                Nonce = nonce,
                Domain = domain,
            };

            //TTL 1 ชม., key = OTP (state)
            await _redis.SetObjectAsync(CacheHelper.CreateGoogleOAuthStateKey(otp), oauthState, TimeSpan.FromHours(1));

            var qs = $"client_id={Uri.EscapeDataString(realm.GoogleClientId)}" +
                     $"&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
                     "&response_type=code" +
                     $"&scope={Uri.EscapeDataString("openid email profile")}" +
                     $"&state={Uri.EscapeDataString(otp)}" +
                     $"&nonce={Uri.EscapeDataString(nonce)}";

            r.GoogleAuthUrl = $"https://accounts.google.com/o/oauth2/v2/auth?{qs}";
            return r;
        }

        //Google redirect กลับมาเรียกตรงนี้ (public) - orgId param คือ path placeholder ไม่ใช่ org จริง
        public async Task<MVPortalSession> HandleGoogleCallback(string orgId, string? code, string? state, string? error)
        {
            var r = new MVPortalSession() { Status = "OK", Description = "Success" };

            if (string.IsNullOrEmpty(state))
            {
                r.Status = "ERROR_MISSING_STATE";
                r.Description = "Missing state parameter";
                return r;
            }

            var redisKey = CacheHelper.CreateGoogleOAuthStateKey(state);
            var oauthState = await _redis.GetObjectAsync<MVGoogleOAuthState>(redisKey);

            if (oauthState == null)
            {
                r.Status = "ERROR_INVALID_OR_EXPIRED_STATE";
                r.Description = "Google login request not found or expired, please try signing in again";
                return r;
            }

            //one-time use ลบทันที
            await _redis.DeleteAsync(redisKey);

            //org จริงมาจาก state เท่านั้น
            repository!.SetCustomOrgId(oauthState.OrgId!);

            if (!string.IsNullOrEmpty(error))
            {
                await repository!.UpdatePortalSessionStatusById(oauthState.PortalSessionId!, "Failed", $"GOOGLE_OAUTH_DENIED - {error}");

                r.Status = "GOOGLE_OAUTH_DENIED";
                r.Description = $"Google sign-in was not completed: {error}";
                return r;
            }

            if (string.IsNullOrEmpty(code))
            {
                await repository!.UpdatePortalSessionStatusById(oauthState.PortalSessionId!, "Failed", "ERROR_MISSING_CODE - Google did not return an authorization code");

                r.Status = "ERROR_MISSING_CODE";
                r.Description = "Google did not return an authorization code";
                return r;
            }

            var session = await repository!.GetPortalSessionById(oauthState.PortalSessionId!);
            if (session == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Portal Session ID [{oauthState.PortalSessionId}] not found";
                return r;
            }

            var page = !string.IsNullOrEmpty(session.PortalPageCode)
                ? await _portalPageService.GetPortalPageByCodeForPublic(oauthState.OrgId!, session.PortalPageCode)
                : null;

            string? idToken;
            try
            {
                var httpClient = _httpClientFactory.CreateClient();
                var tokenRequestBody = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["code"] = code,
                    ["client_id"] = oauthState.ClientId ?? "",
                    ["client_secret"] = oauthState.ClientSecret ?? "",
                    ["redirect_uri"] = oauthState.RedirectUri ?? "",
                    ["grant_type"] = "authorization_code",
                });

                var tokenResponse = await httpClient.PostAsync("https://oauth2.googleapis.com/token", tokenRequestBody);
                var tokenJson = await tokenResponse.Content.ReadAsStringAsync();

                if (!tokenResponse.IsSuccessStatusCode)
                {
                    await repository!.UpdatePortalSessionStatusById(oauthState.PortalSessionId!, "Failed", $"ERROR_GOOGLE_TOKEN_EXCHANGE - {tokenJson}");

                    r.Status = "ERROR_GOOGLE_TOKEN_EXCHANGE";
                    r.Description = "Failed to exchange authorization code with Google";
                    return r;
                }

                using var doc = JsonDocument.Parse(tokenJson);
                idToken = doc.RootElement.TryGetProperty("id_token", out var idTokenEl) ? idTokenEl.GetString() : null;
            }
            catch (Exception ex)
            {
                await repository!.UpdatePortalSessionStatusById(oauthState.PortalSessionId!, "Failed", $"ERROR_GOOGLE_TOKEN_EXCHANGE - {ex.Message}");

                r.Status = "ERROR_GOOGLE_TOKEN_EXCHANGE";
                r.Description = "Failed to exchange authorization code with Google";
                return r;
            }

            if (string.IsNullOrEmpty(idToken))
            {
                await repository!.UpdatePortalSessionStatusById(oauthState.PortalSessionId!, "Failed", "ERROR_GOOGLE_NO_ID_TOKEN - Google did not return an id_token");

                r.Status = "ERROR_GOOGLE_NO_ID_TOKEN";
                r.Description = "Google did not return an id_token";
                return r;
            }

            JwtSecurityToken jwt;
            try
            {
                jwt = new JwtSecurityTokenHandler().ReadJwtToken(idToken);
            }
            catch (Exception)
            {
                await repository!.UpdatePortalSessionStatusById(oauthState.PortalSessionId!, "Failed", "ERROR_GOOGLE_INVALID_ID_TOKEN - Could not parse id_token");

                r.Status = "ERROR_GOOGLE_INVALID_ID_TOKEN";
                r.Description = "Could not parse Google's id_token";
                return r;
            }

            //เช็ค nonce กัน replay
            var nonceClaim = jwt.Claims.FirstOrDefault(c => c.Type == "nonce")?.Value;
            if (!string.Equals(nonceClaim, oauthState.Nonce, StringComparison.Ordinal))
            {
                await repository!.UpdatePortalSessionStatusById(oauthState.PortalSessionId!, "Failed", "ERROR_NONCE_MISMATCH - nonce in Google's id_token does not match");

                r.Status = "ERROR_NONCE_MISMATCH";
                r.Description = "Security check failed (nonce mismatch), please try signing in again";
                return r;
            }

            var claimsJson = JsonSerializer.Serialize(jwt.Claims.ToDictionary(c => c.Type, c => c.Value));

            var realmResult = page?.RealmId != null
                ? await _portalRealmService.GetRealmById(oauthState.OrgId!, page.RealmId.ToString()!)
                : null;
            var usernameClaimName = realmResult?.Realm?.UsernameClaimName ?? "email";
            var userName = jwt.Claims.FirstOrDefault(c => c.Type == usernameClaimName)?.Value;

            var (allowed, rejectReason) = page?.RealmId != null
                ? await _portalRealmService.CheckAuthUserAllowed(oauthState.OrgId!, page.RealmId.ToString()!, userName)
                : (true, (string?)null);

            if (!allowed)
            {
                await repository!.UpdatePortalSessionStatusById(oauthState.PortalSessionId!, "Failed", rejectReason, userName, claimsJson);

                r.Status = "ERROR_USER_NOT_ALLOWED";
                r.Description = rejectReason ?? "This Google account is not allowed to sign in";
                return r;
            }

            var redirectUrl = page != null
                ? await ComputeRedirectUrl(page, oauthState.OrgId!, oauthState.PortalSessionId!, session.ParametersJson, oauthState.Domain)
                : null;
            var updatedSession = await repository!.UpdatePortalSessionStatusById(oauthState.PortalSessionId!, "Authorized", null, userName, claimsJson);

            r.PortalSession = updatedSession;
            r.RedirectUrl = redirectUrl;
            return r;
        }

        //map ชื่อ token $(portal.xxx) ใน template -> ชื่อ parameter จริงที่ Mikrotik ส่งมา
        private static readonly Dictionary<string, string> KnownPortalParameterTokens = new(StringComparer.Ordinal)
        {
            ["portal.link-org"] = "link-org",
            ["portal.link-login-only"] = "link-login-only",
        };

        //$(radius.xxx) ค่า placeholder ไปก่อน อนาคตจะออกใบงานอีกทีว่าต้องดึงค่าจริงยังไง
        private static readonly Dictionary<string, string> RadiusPlaceholderTokens = new(StringComparer.Ordinal)
        {
            ["radius.username"] = "user",
            ["radius.password"] = "password",
        };

        private static readonly System.Text.RegularExpressions.Regex PortalParameterTokenRegex =
            new(@"\$\(([\w.\-]+)\)", System.Text.RegularExpressions.RegexOptions.Compiled);

        //render internal page (public) ตอน Mikrotik เปิดหน้านี้หลัง login สำเร็จ
        public async Task<(string? Html, string? Error)> RenderInternalPage(string otp)
        {
            if (string.IsNullOrWhiteSpace(otp))
            {
                return (null, "Missing otp");
            }

            var portalSessionId = await _redis.GetAsync(CacheHelper.CreatePortalPageRedirectOtpKey(otp));
            if (string.IsNullOrEmpty(portalSessionId))
            {
                return (null, "This link has expired or is invalid, please sign in again");
            }

            repository!.SetCustomOrgId("global");
            var session = await repository!.GetPortalSessionById(portalSessionId);
            if (session == null || string.IsNullOrEmpty(session.OrgId))
            {
                return (null, "Session not found");
            }

            var page = !string.IsNullOrEmpty(session.PortalPageCode)
                ? await _portalPageService.GetPortalPageByCodeForPublic(session.OrgId, session.PortalPageCode)
                : null;

            if (page == null || string.IsNullOrEmpty(page.RedirectHtmlTemplate))
            {
                return (null, "Redirect page is not configured");
            }

            var mikrotikParams = await _redis.GetObjectAsync<Dictionary<string, string>>(
                CacheHelper.CreatePortalSessionParamsKey(session.OrgId, portalSessionId)) ?? new Dictionary<string, string>();

            var html = PortalParameterTokenRegex.Replace(page.RedirectHtmlTemplate, match =>
            {
                var tokenName = match.Groups[1].Value;

                if (RadiusPlaceholderTokens.TryGetValue(tokenName, out var radiusValue))
                {
                    return radiusValue;
                }

                if (!KnownPortalParameterTokens.TryGetValue(tokenName, out var mikrotikParamName))
                {
                    return match.Value; //token ไม่รู้จัก ไม่แทนที่
                }

                return mikrotikParams.TryGetValue(mikrotikParamName, out var paramValue) ? paramValue : match.Value;
            });

            return (html, null);
        }
    }
}
