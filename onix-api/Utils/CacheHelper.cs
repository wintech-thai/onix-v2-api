
namespace Its.Onix.Api.Utils
{
    public class CacheHelper
    {
        public static string CreateApiOtpKey(string orgId, string apiName)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";

            var key = $"{orgId}:{environment}:{apiName}";
            return key;
        }

        public static string CreateBankApiTokenKey(string orgId, string apiName)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";

            var key = $"BankApiToken:{environment}:{orgId}:{apiName}";
            return key;
        }

        public static string CreateLoginSessionKey(string userName)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";

            var key = $"LoginSession:{environment}:{userName}";
            return key;
        }

        public static string CreateCustomerLoginSessionKey(string userName)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";

            var key = $"CustomerLoginSession:{environment}:{userName}";
            return key;
        }

        public static string CreateAdminLoginSessionKey(string userName)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";

            var key = $"AdminLoginSession:{environment}:{userName}";
            return key;
        }

        public static string CreateAuditLogStreamKey()
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";

            var key = $"AuditLog:{environment}";
            return key;
        }

        public static string CreateAgentStatStreamKey()
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";

            var key = $"AgentStat:{environment}";
            return key;
        }

        public static string CreateScanItemActionCacheLoaderKey(string orgId)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";
            var key = $"CacheLoader:{environment}:ScanItemActions:{orgId}";
            return key;
        }

        public static string CreateCustomRoleCacheLoaderKey(string orgId)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";
            var key = $"CustomRole:{environment}:{orgId}";
            return key;
        }

        public static string CreateScanItemActionCacheLoaderKey_V2(string orgId, string actionId)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";
            var key = $"CacheLoader:{environment}:ScanItemActions:{orgId}:{actionId}";
            return key;
        }

        public static string CreateAgentKey(string orgId)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";
            var key = $"Agent:{environment}:AgentId:{orgId}";
            return key;
        }

        public static string CreateJwtSignKey()
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";
            var key = $"JwtSignKey:{environment}:CreateJwtSignKey";
            return key;
        }

        public static string CreateRefreshTokenKey(string uid)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";
            var key = $"RefreshToken:{environment}:{uid}";
            return key;
        }

        public static string CreateOrgMetaDataKey(string orgId)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";
            var key = $"OrgMetaData:{environment}:{orgId}";
            return key;
        }

        public static string CreatePointTriggerCustRegisterKey(string orgId)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";
            var key = $"PointTrigger:{environment}:CustRegisterPointTrigger:{orgId}";
            return key;
        }

        public static string CreateMerchantDailyTxKey(string orgId, string merchantId)
        {
            var yyyymmdd = DateTime.Now.ToString("yyyyMMdd");
            
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";
            var key = $"MerchantDailyTx:{environment}:{orgId}:{yyyymmdd}:{merchantId}";
            return key;
        }

        public static string CreatePayInBankAccountDailyTxKey(string orgId, string bankAccountId)
        {
            var yyyymmdd = DateTime.Now.ToString("yyyyMMdd");
            
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";
            var key = $"PayInBankAccountDailyTx:{environment}:{orgId}:{yyyymmdd}:{bankAccountId}";
            return key;
        }

        public static string CreatePayInSlipUploadTokenKey(string orgId)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";
            var key = $"{orgId}:{environment}:PayInSlipUpload";
            return key;
        }

        public static string CreatePayOutSlipUploadTokenKey(string orgId)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";
            var key = $"{orgId}:{environment}:PayOutSlipUpload";
            return key;
        }

        public static string CreatePayInStatusTokenKey(string orgId)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";
            var key = $"{orgId}:{environment}:PayInStatus";
            return key;
        }

        public static string CreateBrandConfigKey(string orgId)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";
            var key = $"BrandConfig:{environment}:{orgId}";
            return key;
        }

        // x093 4 : ใช้โดย PaymentConfirmationController (anonymous endpoint) เพื่อ authen header PP-API-KEY
        public static string CreateSystemPaymentConfirmationKeyCacheKey(string orgId)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";
            var key = $"SystemPaymentConfirmationKey:{environment}:{orgId}";
            return key;
        }

        public static string CreateBrandLogoImageKey(string orgId)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";
            var key = $"BrandLogoImage:{environment}:{orgId}";
            return key;
        }

        public static string CreateClientIpSourceKey(string orgId, string scope)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";
            var key = $"ClientIpSource:{environment}:{orgId}:{scope}";
            return key;
        }

        public static string CreateRiskPolicyKey(string orgId, string riskPolicyId)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";
            var key = $"RiskPolicy:{environment}:{orgId}:{riskPolicyId}";
            return key;
        }

        public static string CreateOrganizationPolicyKey(string orgId)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";
            var key = $"OrganizationPolicy:{environment}:{orgId}";
            return key;
        }

        public static string CreatePortalPageRedirectOtpKey(string otp)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";
            var key = $"PortalPageRedirectOtp:{environment}:{otp}";
            return key;
        }

        public static string CreatePortalSessionParamsKey(string orgId, string portalSessionId)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";
            var key = $"PortalSessionParams:{environment}:{orgId}:{portalSessionId}";
            return key;
        }

        public static string CreateGoogleOAuthStateKey(string otp)
        {
            string environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Local";
            var key = $"GoogleOAuthState:{environment}:{otp}";
            return key;
        }

        public static string CreateScanItemActionKey(string orgId)
        {
            //TODO : Use environment as key component
            return $"{orgId}:ScanItemAction";
        }

        public static string CreateScanItemActionKey_V2(string orgId, string actionId)
        {
            //TODO : Use environment as key component
            return $"{orgId}:ScanItemAction:{actionId}";
        }

        public static string CreateScanItemTemplateKey(string orgId)
        {
            //TODO : Use environment as key component
            return $"{orgId}:ScanItemTemplate";
        }
    }
}
