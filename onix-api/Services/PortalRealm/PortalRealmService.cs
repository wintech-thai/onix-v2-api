using Its.Onix.Api.Models;
using Its.Onix.Api.ModelsViews;
using Its.Onix.Api.ViewsModels;
using Its.Onix.Api.Database.Repositories;
using Its.Onix.Api.Utils;

namespace Its.Onix.Api.Services
{
    public class PortalRealmService : BaseService, IPortalRealmService
    {
        private readonly IPortalRealmRepository? repository = null;

        public PortalRealmService(IPortalRealmRepository repo) : base()
        {
            repository = repo;
        }

        public async Task<IEnumerable<MPortalRealm>> GetRealms(string orgId, VMPortalRealm param)
        {
            repository!.SetCustomOrgId(orgId);
            return await repository!.GetRealms(param);
        }

        public Task<int> GetRealmCount(string orgId, VMPortalRealm param)
        {
            repository!.SetCustomOrgId(orgId);
            return repository!.GetRealmCount(param);
        }

        public async Task<MVPortalRealm> GetRealmById(string orgId, string realmId)
        {
            var r = new MVPortalRealm() { Status = "OK", Description = "Success" };

            repository!.SetCustomOrgId(orgId);
            var result = await repository!.GetRealmById(realmId);

            if (result == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Realm ID [{realmId}] not found";
                return r;
            }

            r.Realm = result;
            return r;
        }

        public async Task<MVPortalRealm> AddRealm(string orgId, MPortalRealm realm)
        {
            var r = new MVPortalRealm() { Status = "OK", Description = "Success" };

            if (string.IsNullOrWhiteSpace(realm.RealmName))
            {
                r.Status = "ERROR_VALIDATION_REALM_NAME";
                r.Description = "Realm name is required";
                return r;
            }

            if (realm.AuthType != "Native" && realm.AuthType != "Google")
            {
                r.Status = "ERROR_AUTH_TYPE_NOT_SUPPORTED";
                r.Description = $"Auth type [{realm.AuthType}] is not supported";
                return r;
            }

            if (realm.AuthType == "Google" && (string.IsNullOrWhiteSpace(realm.GoogleClientId) || string.IsNullOrWhiteSpace(realm.GoogleClientSecret)))
            {
                r.Status = "ERROR_VALIDATION_GOOGLE_CREDENTIALS";
                r.Description = "Client ID and Client Secret are required for Google auth type";
                return r;
            }

            repository!.SetCustomOrgId(orgId);

            var existing = await repository!.GetRealmByName(realm.RealmName!);
            if (existing != null)
            {
                r.Status = "NAME_DUPLICATE";
                r.Description = $"Realm name [{realm.RealmName}] is already used in this organization";
                return r;
            }

            var result = await repository!.AddRealm(realm);

            r.Realm = result;
            return r;
        }

        public async Task<MVPortalRealm> UpdateRealmById(string orgId, string realmId, MPortalRealm realm)
        {
            var r = new MVPortalRealm() { Status = "OK", Description = "Success" };

            if (string.IsNullOrWhiteSpace(realm.RealmName))
            {
                r.Status = "ERROR_VALIDATION_REALM_NAME";
                r.Description = "Realm name is required";
                return r;
            }

            repository!.SetCustomOrgId(orgId);

            var existing = await repository!.GetRealmByName(realm.RealmName!);
            if (existing != null && existing.RealmId.ToString() != realmId)
            {
                r.Status = "NAME_DUPLICATE";
                r.Description = $"Realm name [{realm.RealmName}] is already used in this organization";
                return r;
            }

            var current = await repository!.GetRealmById(realmId);
            if (current?.AuthType == "Google" && (string.IsNullOrWhiteSpace(realm.GoogleClientId) || string.IsNullOrWhiteSpace(realm.GoogleClientSecret)))
            {
                r.Status = "ERROR_VALIDATION_GOOGLE_CREDENTIALS";
                r.Description = "Client ID and Client Secret are required for Google auth type";
                return r;
            }

            var result = await repository!.UpdateRealmById(realmId, realm);
            if (result == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Realm ID [{realmId}] not found";
                return r;
            }

            r.Realm = result;
            return r;
        }

        public async Task<MVPortalRealm> DeleteRealmById(string orgId, string realmId)
        {
            var r = new MVPortalRealm() { Status = "OK", Description = "Success" };

            repository!.SetCustomOrgId(orgId);
            var result = await repository!.DeleteRealmById(realmId);

            if (result == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Realm ID [{realmId}] not found";
                return r;
            }

            r.Realm = result;
            return r;
        }

        public async Task<IEnumerable<MPortalRealmUser>> GetRealmUsers(string orgId, string realmId, VMPortalRealmUser param)
        {
            repository!.SetCustomOrgId(orgId);
            var result = await repository!.GetRealmUsers(realmId, param);

            //ไม่ส่ง hash password กลับไปฝั่ง frontend
            result.ForEach(x => x.EncryptedPassword = null);
            return result;
        }

        public Task<int> GetRealmUserCount(string orgId, string realmId, VMPortalRealmUser param)
        {
            repository!.SetCustomOrgId(orgId);
            return repository!.GetRealmUserCount(realmId, param);
        }

        public async Task<MVPortalRealmUser> GetRealmUserById(string orgId, string realmUserId)
        {
            var r = new MVPortalRealmUser() { Status = "OK", Description = "Success" };

            repository!.SetCustomOrgId(orgId);
            var result = await repository!.GetRealmUserById(realmUserId);

            if (result == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Realm User ID [{realmUserId}] not found";
                return r;
            }

            result.EncryptedPassword = null;
            r.RealmUser = result;
            return r;
        }

        public async Task<MVPortalRealmUser> AddRealmUser(string orgId, string realmId, MPortalRealmUser user)
        {
            var r = new MVPortalRealmUser() { Status = "OK", Description = "Success" };

            if (string.IsNullOrWhiteSpace(user.UserName))
            {
                r.Status = "ERROR_VALIDATION_USERNAME";
                r.Description = "Username is required";
                return r;
            }

            repository!.SetCustomOrgId(orgId);

            var realm = await repository!.GetRealmById(realmId);
            if (realm == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Realm ID [{realmId}] not found";
                return r;
            }

            //Google realm ยืมตารางนี้มาเก็บแค่ allowlist username เฉย ๆ - password จริงคือ password เข้า Google ของผู้ใช้เอง ไม่ต้องเก็บ/validate ที่นี่
            var isGoogleRealm = (realm.AuthType ?? "").Equals("Google", StringComparison.OrdinalIgnoreCase);
            if (!isGoogleRealm)
            {
                var pwdValidation = ValidationUtils.ValidatePassword(user.Password ?? "");
                if (pwdValidation.Status != "OK")
                {
                    r.Status = pwdValidation.Status!;
                    r.Description = pwdValidation.Description!;
                    return r;
                }
            }

            var existing = await repository!.GetRealmUserByUserName(realmId, user.UserName!);
            if (existing != null)
            {
                r.Status = "USERNAME_DUPLICATE";
                r.Description = $"Username [{user.UserName}] already exists in this realm";
                return r;
            }

            user.RealmId = realm.RealmId;
            user.EncryptedPassword = isGoogleRealm ? null : PasswordHashUtils.HashPassword(user.Password!);

            var result = await repository!.AddRealmUser(user);
            result.EncryptedPassword = null;

            r.RealmUser = result;
            return r;
        }

        public async Task<MVPortalRealmUser> UpdateRealmUserById(string orgId, string realmUserId, MPortalRealmUser user)
        {
            var r = new MVPortalRealmUser() { Status = "OK", Description = "Success" };

            var allowedValidation = ValidationUtils.ValidateTimeOfDayRange(user.AllowedTimeEnabled, user.AllowedTimeFrom, user.AllowedTimeTo);
            if (allowedValidation.Status != "OK")
            {
                r.Status = allowedValidation.Status!;
                r.Description = allowedValidation.Description!;
                return r;
            }

            var blockedValidation = ValidationUtils.ValidateTimeOfDayRange(user.BlockedTimeEnabled, user.BlockedTimeFrom, user.BlockedTimeTo);
            if (blockedValidation.Status != "OK")
            {
                r.Status = blockedValidation.Status!;
                r.Description = blockedValidation.Description!;
                return r;
            }

            repository!.SetCustomOrgId(orgId);
            var result = await repository!.UpdateRealmUserById(realmUserId, user);

            if (result == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Realm User ID [{realmUserId}] not found";
                return r;
            }

            result.EncryptedPassword = null;
            r.RealmUser = result;
            return r;
        }

        public async Task<MVPortalRealmUser> ResetRealmUserPasswordById(string orgId, string realmUserId, string password)
        {
            var r = new MVPortalRealmUser() { Status = "OK", Description = "Success" };

            var pwdValidation = ValidationUtils.ValidatePassword(password);
            if (pwdValidation.Status != "OK")
            {
                r.Status = pwdValidation.Status!;
                r.Description = pwdValidation.Description!;
                return r;
            }

            repository!.SetCustomOrgId(orgId);
            var encrypted = PasswordHashUtils.HashPassword(password);
            var result = await repository!.ResetRealmUserPasswordById(realmUserId, encrypted);

            if (result == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Realm User ID [{realmUserId}] not found";
                return r;
            }

            result.EncryptedPassword = null;
            r.RealmUser = result;
            return r;
        }

        public async Task<MVPortalRealmUser> UpdateRealmUserStatusById(string orgId, string realmUserId, bool isEnabled)
        {
            var r = new MVPortalRealmUser() { Status = "OK", Description = "Success" };

            repository!.SetCustomOrgId(orgId);
            var result = await repository!.UpdateRealmUserStatusById(realmUserId, isEnabled);

            if (result == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Realm User ID [{realmUserId}] not found";
                return r;
            }

            result.EncryptedPassword = null;
            r.RealmUser = result;
            return r;
        }

        public async Task<MVPortalRealmUser> VerifyRealmUserLogin(string orgId, string realmId, string userName, string password)
        {
            var r = new MVPortalRealmUser() { Status = "OK", Description = "Success" };

            repository!.SetCustomOrgId(orgId);
            var user = await repository!.GetRealmUserByUserName(realmId, userName);

            //เหตุผลเดียวกันทั้งไม่เจอ user และ password ผิด กันคนเดาว่า username นี้มีอยู่จริงไหม
            var wrongCredsDesc = "Username or password is incorrect";

            if (user == null)
            {
                r.Status = "INVALID_CREDENTIALS";
                r.Description = wrongCredsDesc;
                return r;
            }

            var blacklisted = await repository!.GetBlacklistUserByUserName(realmId, userName);
            if (blacklisted != null)
            {
                r.Status = "USER_BLACKLISTED";
                r.Description = "This user is blacklisted";
                return r;
            }

            if (user.IsEnabled != true)
            {
                r.Status = "USER_DISABLED";
                r.Description = "This user is disabled";
                return r;
            }

            if (!PasswordHashUtils.VerifyPassword(user.EncryptedPassword ?? "", password))
            {
                r.Status = "INVALID_CREDENTIALS";
                r.Description = wrongCredsDesc;
                return r;
            }

            var timeCheck = LoginTimePolicyUtils.Check(user);
            if (!timeCheck.Allowed)
            {
                r.Status = "LOGIN_TIME_NOT_ALLOWED";
                r.Description = timeCheck.RejectReason;
                return r;
            }

            var updated = await repository!.UpdateRealmUserLastSeenById(user.RealmUserId!.Value.ToString());

            r.RealmUser = updated ?? user;
            r.RealmUser.EncryptedPassword = null;
            return r;
        }

        public async Task<MVPortalRealmUser> DeleteRealmUserById(string orgId, string realmUserId)
        {
            var r = new MVPortalRealmUser() { Status = "OK", Description = "Success" };

            repository!.SetCustomOrgId(orgId);
            var result = await repository!.DeleteRealmUserById(realmUserId);

            if (result == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Realm User ID [{realmUserId}] not found";
                return r;
            }

            r.RealmUser = result;
            return r;
        }

        public async Task<IEnumerable<MPortalBlacklistUser>> GetBlacklistUsers(string orgId, string realmId, VMPortalBlacklistUser param)
        {
            repository!.SetCustomOrgId(orgId);
            return await repository!.GetBlacklistUsers(realmId, param);
        }

        public Task<int> GetBlacklistUserCount(string orgId, string realmId, VMPortalBlacklistUser param)
        {
            repository!.SetCustomOrgId(orgId);
            return repository!.GetBlacklistUserCount(realmId, param);
        }

        public async Task<MVPortalBlacklistUser> GetBlacklistUserById(string orgId, string blacklistUserId)
        {
            var r = new MVPortalBlacklistUser() { Status = "OK", Description = "Success" };

            repository!.SetCustomOrgId(orgId);
            var result = await repository!.GetBlacklistUserById(blacklistUserId);

            if (result == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Blacklist User ID [{blacklistUserId}] not found";
                return r;
            }

            r.BlacklistUser = result;
            return r;
        }

        public async Task<MVPortalBlacklistUser> AddBlacklistUser(string orgId, string realmId, MPortalBlacklistUser user)
        {
            var r = new MVPortalBlacklistUser() { Status = "OK", Description = "Success" };

            if (string.IsNullOrWhiteSpace(user.UserName))
            {
                r.Status = "ERROR_VALIDATION_USERNAME";
                r.Description = "Username is required";
                return r;
            }

            repository!.SetCustomOrgId(orgId);

            var realm = await repository!.GetRealmById(realmId);
            if (realm == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Realm ID [{realmId}] not found";
                return r;
            }

            var existing = await repository!.GetBlacklistUserByUserName(realmId, user.UserName!);
            if (existing != null)
            {
                r.Status = "USERNAME_DUPLICATE";
                r.Description = $"Username [{user.UserName}] already exists in this realm's blacklist";
                return r;
            }

            user.RealmId = realm.RealmId;

            var result = await repository!.AddBlacklistUser(user);

            r.BlacklistUser = result;
            return r;
        }

        public async Task<MVPortalBlacklistUser> UpdateBlacklistUserById(string orgId, string blacklistUserId, MPortalBlacklistUser user)
        {
            var r = new MVPortalBlacklistUser() { Status = "OK", Description = "Success" };

            repository!.SetCustomOrgId(orgId);
            var result = await repository!.UpdateBlacklistUserById(blacklistUserId, user);

            if (result == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Blacklist User ID [{blacklistUserId}] not found";
                return r;
            }

            r.BlacklistUser = result;
            return r;
        }

        public async Task<MVPortalBlacklistUser> DeleteBlacklistUserById(string orgId, string blacklistUserId)
        {
            var r = new MVPortalBlacklistUser() { Status = "OK", Description = "Success" };

            repository!.SetCustomOrgId(orgId);
            var result = await repository!.DeleteBlacklistUserById(blacklistUserId);

            if (result == null)
            {
                r.Status = "NOTFOUND";
                r.Description = $"Blacklist User ID [{blacklistUserId}] not found";
                return r;
            }

            r.BlacklistUser = result;
            return r;
        }

        //blacklist เช็คทุกกรณี, allowlist เช็คเฉพาะตอน AllowAllAuthUsers = false
        public async Task<(bool Allowed, string? RejectReason)> CheckAuthUserAllowed(string orgId, string realmId, string? userName)
        {
            if (string.IsNullOrWhiteSpace(userName))
            {
                return (false, "USERNAME_CLAIM_NOT_FOUND - configured username claim was not present in the id token");
            }

            repository!.SetCustomOrgId(orgId);

            var realm = await repository!.GetRealmById(realmId);
            var allowAll = realm?.AllowAllAuthUsers ?? true;

            MPortalRealmUser? allowlisted = null;

            if (!allowAll)
            {
                allowlisted = await repository!.GetRealmUserByUserName(realmId, userName);
                if (allowlisted == null)
                {
                    return (false, "USER_NOT_IN_ALLOWLIST - username is not in this realm's allowlist");
                }

                if (allowlisted.IsEnabled != true)
                {
                    //เช็คต่อเพื่อ reason ที่ชัดเจนกว่าถ้าโดน blacklist ด้วย
                    var blacklistedWhileDisabled = await repository!.GetBlacklistUserByUserName(realmId, userName);
                    if (blacklistedWhileDisabled != null)
                    {
                        return (false, "USER_BLACKLISTED - username is in this realm's blacklist");
                    }

                    return (false, "USER_DISABLED - username is in the allowlist but disabled");
                }
            }

            var blacklisted = await repository!.GetBlacklistUserByUserName(realmId, userName);
            if (blacklisted != null)
            {
                return (false, "USER_BLACKLISTED - username is in this realm's blacklist");
            }

            //Allow-all realm ก็ต้องเช็ค time policy ถ้ามี allowlist row
            allowlisted ??= await repository!.GetRealmUserByUserName(realmId, userName);
            if (allowlisted != null)
            {
                var timeCheck = LoginTimePolicyUtils.Check(allowlisted);
                if (!timeCheck.Allowed)
                {
                    return (false, timeCheck.RejectReason);
                }
            }

            return (true, null);
        }
    }
}
