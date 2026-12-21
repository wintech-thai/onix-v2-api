using Its.Onix.Api.Models;
using Its.Onix.Api.Database.Repositories;
using Its.Onix.Api.ModelsViews;
using Its.Onix.Api.Utils;
using Its.Onix.Api.ViewsModels;
using System.Text.Json;

namespace Its.Onix.Api.Services
{
    public class OrganizationService : BaseService, IOrganizationService
    {
        private readonly IOrganizationRepository? repository = null;
        private readonly IOrganizationUserRepository _orgUserRepo;
        private readonly IUserService userService;
        private readonly IMerchantService merchantService;
        private readonly IPointService _pointSvc;
        private readonly IStorageUtils _storageUtil;
        private readonly IRedisHelper _redis;

        public OrganizationService(
            IOrganizationRepository repo,
            IOrganizationUserRepository orgUserRepo,
            IUserService userSvc,
            IMerchantService merchantSvc,
            IPointService pointSvc,
            IStorageUtils storageUtil,
            IRedisHelper redis) : base()
        {
            repository = repo;
            userService = userSvc;
            merchantService = merchantSvc;
            _pointSvc = pointSvc;
            _storageUtil = storageUtil;
            _orgUserRepo = orgUserRepo;
            _redis = redis;
        }

        public bool IsOrgIdExist(string orgId)
        {
            var isExist = repository!.IsCustomOrgIdExist(orgId!);
            return isExist;
        }

        public MVOrganization AddOrganization(string orgId, MOrganization org)
        {
            var customOrgId = org.OrgCustomId;
            repository!.SetCustomOrgId(customOrgId!);
            
            var r = new MVOrganization()
            {
                Status = "OK",
                Description = "Success"
            };

            if (string.IsNullOrEmpty(customOrgId))
            {
                r.Status = "ORGANIZATION_ID_REQUIRED";
                r.Description = $"Organization ID is required !!!";

                return r;
            }

            var isExist = repository!.IsCustomOrgIdExist(customOrgId!);
            if (isExist)
            {
                r.Status = "ORGANIZATION_DUPLICATE";
                r.Description = $"Organization ID is duplicate [{customOrgId}] !!!";

                return r;
            }

            var orgType = org.OrgType;
            if (string.IsNullOrEmpty(orgType))
            {
                r.Status = "ORGANIZATION_TYPE_REQUIRED";
                r.Description = $"Organization type is required !!!";

                return r;
            }

            if ((orgType == "PLEASE-PAYMENT") && org.Merchant == null)
            {
                //ถ้าเป็น PLEASE-PAYMENT จะต้องมีข้อมูล Merchant ด้วย
                r.Status = "MERCHANT_INFO_REQUIRED";
                r.Description = $"Merchant info is required for organization type [{orgType}] !!!";

                return r;
            }

            var result = repository!.AddOrganization(org);
            if (result == null)
            {
                r.Status = "FAILED_TO_ADD_ORGANIZATION";
                r.Description = "Failed to add organization !!!";

                return r;
            }

            if (orgType == "PLEASE-PAYMENT" || orgType == "PLEASE-ERP")
            {
                var merchant = org.Merchant!;
                merchant.OrgId = customOrgId;
                merchant.Status = org.Status;

                var t = merchantService.AddMerchant(customOrgId, merchant);
                var vmMerchant = t.Result;

                if (vmMerchant.Status != "OK")
                {
                    r.Status = vmMerchant.Status;
                    r.Description = vmMerchant.Description;

                    return r;
                }

                result.Merchant = vmMerchant.Merchant;
            }

            r.Organization = result;
            return r;
        }

        public Task<MOrganization> GetOrganization(string orgId)
        {
            repository!.SetCustomOrgId(orgId);
            var t = repository!.GetOrganization();

            var org = t.Result;

            if (!string.IsNullOrEmpty(org.LogoImagePath))
            {
                var validFor = TimeSpan.FromMinutes(60);
                var contentType = "image/png";
                org.LogoImageUrl = _storageUtil.GenerateDownloadUrl(org.LogoImagePath!, validFor, contentType);
            }
                
            return t;
        }

        public async Task<List<MOrganization>> GetOrganizations(VMOrganization param)
        {
            var result = await repository!.GetOrganizations(param);

            var pointBalanceAggr = await _pointSvc.GetWalletBalancesGroupByRefId("global", "TenantPoint");
            var dict = pointBalanceAggr.ToDictionary(g => $"{g.RefId!}", g => g.PointBalanceDecimal);

            foreach (var org in result)
            {
                org.CurrentPointBalance = 0;
                if (org.OrgId != null && dict.TryGetValue(org.OrgId.ToString()!, out var currentPointBalance))
                {
                    org.CurrentPointBalance = currentPointBalance;
                }
            }

            return result;
        }

        public async Task<int> GetOrganizationCount(VMOrganization param)
        {
            var result = await repository!.GetOrganizationCount(param);
            return result;
        }

        public IEnumerable<MOrganizationUser> GetUserAllowedOrganization(string userName)
        {
            var result = repository!.GetUserAllowedOrganization(userName);
            return result;
        }

        public IEnumerable<MOrganizationUser> GetUserAllowedOrganizations(string userName, string orgType)
        {
            var result = repository!.GetUserAllowedOrganizations(userName, orgType);
            return result;
        }

        public bool IsUserNameExist(string orgId, string userName)
        {
            repository!.SetCustomOrgId(orgId);
            var result = repository!.IsUserNameExist(userName);

            return result;
        }

        private ValidationResult ValidateImageFormat(string bucket, MOrganization org)
        {
            ulong maxFileSize = 1 * 1024 * 1024; // 1 MB
            int maxWidth = 512;
            int maxHeight = 512;

            //วิธีนี้ใช้ได้แต่เฉพาะไฟล์ PNG เท่านั้น
            var r = new ValidationResult() { Status = "OK", Description = "" };

            var obj = _storageUtil.GetStorageObject(bucket, org.LogoImagePath!);
            if (obj == null)
            {
                r.Status = "OBJECT_NOT_FOUND";
                r.Description = $"Object name [{org.LogoImagePath}] not found !!!";
                return r;
            }

            if (obj.Size > maxFileSize)
            {
                r.Status = "FILE_TOO_BIG";
                r.Description = $"File must be less than 1MB !!!";
                return r;
            }

            if (obj.ContentType != "image/png")
            {
                r.Status = "FILE_TYPE_NOT_PNG";
                r.Description = $"Content type must be 'image/png' !!!";
                return r;
            }

            var t = _storageUtil.PartialDownloadToStream(bucket, org.LogoImagePath!, 0, 24);
            var header = t.Result;

            if (header.Length < 24)
            {
                r.Status = "NOT_VALID_PNG_FILE";
                r.Description = "File is not a valid PNG image!!!";
                return r;
            }

            int width = ServiceUtils.ReadInt32BigEndian(header, 16);
            int height = ServiceUtils.ReadInt32BigEndian(header, 20);

            if (width > maxWidth || height > maxHeight)
            {
                r.Status = "INVALID_IMAGE_DIMENSION";
                r.Description = $"Image dimention [w={width},h={height}] must be less than [w={maxWidth},h={maxHeight}]";
                return r;
            }

            return r;
        }

        private void DeleteStorageObject(MOrganization m)
        {
            var objectName = m.LogoImagePath;
            var bucket = Environment.GetEnvironmentVariable("STORAGE_BUCKET")!;
            _storageUtil.DeleteObject(bucket, objectName!);
        }

        private void NormalizeFields(MOrganization org)
        {
            if (org.ChannelsArray == null)
            {
                org.ChannelsArray = [];
            }
            org.Channels = JsonSerializer.Serialize(org.ChannelsArray);

            if (org.AddressesArray == null)
            {
                org.AddressesArray = [];
            }
            org.Addresses = JsonSerializer.Serialize(org.AddressesArray);
        }
        
        //ฟอร์ม Edit Tenant (Admin) กับ Company Profile (Merchant) แก้คนละ field กัน ถ้าไม่ merge ของเดิมไว้
        //ฝั่งที่ไม่ได้ส่ง field นั้นมาจะโดนเซ็ตเป็น null ทับของอีกฝั่งทุกครั้งที่ save (เช่น save Company Profile แล้ว OrgName/Status ที่ Admin ตั้งไว้หาย)
        private static void FillMissingFields(MOrganization org, MOrganization existing)
        {
            org.OrgName ??= existing.OrgName;
            org.OrgDescription ??= existing.OrgDescription;
            org.Tags ??= existing.Tags;
            org.Status ??= existing.Status;
            org.StatusReason ??= existing.StatusReason;
            org.OrgNameTh ??= existing.OrgNameTh;
            org.OrgNameEn ??= existing.OrgNameEn;
            org.ContactNameTh ??= existing.ContactNameTh;
            org.ContactNameEn ??= existing.ContactNameEn;
            org.AddressTh ??= existing.AddressTh;
            org.AddressEn ??= existing.AddressEn;
            org.Phone ??= existing.Phone;
            org.Fax ??= existing.Fax;
            org.Email ??= existing.Email;
            org.TaxId ??= existing.TaxId;
            org.Website ??= existing.Website;
            org.LogoImageBase64 ??= existing.LogoImageBase64;
            org.LogoImagePath ??= existing.LogoImagePath;
            org.Addresses ??= existing.Addresses;
            org.Channels ??= existing.Channels;
        }

        public async Task<MVOrganization> UpdateOrganization(string orgId, MOrganization org)
        {
            repository!.SetCustomOrgId(orgId);

            var r = new MVOrganization()
            {
                Status = "OK",
                Description = "Success"
            };

            NormalizeFields(org);

            if (!string.IsNullOrEmpty(org.LogoImagePath))
            {
                if (!_storageUtil.IsObjectExist(org.LogoImagePath))
                {
                    r.Status = "OBJECT_NOT_FOUND";
                    r.Description = $"Object name [{org.LogoImagePath}] not found!!!";

                    return r;
                }

                var bucket = Environment.GetEnvironmentVariable("STORAGE_BUCKET")!;

                //Allow only PNG to be uploaded
                var validateResult = ValidateImageFormat(bucket, org);
                if (validateResult.Status != "OK")
                {
                    //ให้ลบไฟล์ที่ upload มาออกไปเลย ไม่เก็บไว้ให้เป็นภาระ
                    DeleteStorageObject(org);

                    r.Status = validateResult.Status;
                    r.Description = validateResult.Description;
                    return r;
                }

                //Update metadata onix-is-temp-file to 'false'
                _storageUtil.UpdateMetaData(bucket, org.LogoImagePath, "onix-is-temp-file", "false");
            }

            var existing = await repository.GetOrganization();
            FillMissingFields(org, existing);

            r.Organization = await repository.UpdateOrganization(org);

            return r;
        }

        public Task<MOrganization> GetCompanyProfile(string orgId)
        {
            return GetOrganization(orgId);
        }

        public async Task<MVOrganization> UpdateCompanyProfile(string orgId, MOrganization org)
        {
            repository!.SetCustomOrgId(orgId);

            var r = new MVOrganization()
            {
                Status = "OK",
                Description = "Success"
            };

            var existing = await repository.GetOrganization();
            FillMissingFields(org, existing);

            r.Organization = await repository.UpdateOrganization(org);

            return r;
        }

        public async Task<MVOrganization?> UpdateOrganizationStatus(string orgId, string status, string? statusReason)
        {
            repository!.SetCustomOrgId(orgId);
            var validStatus = new string[] { "Active", "Disabled", "Pending" };

            var r = new MVOrganization()
            {
                Status = "OK",
                Description = "Success"
            };

            if (!validStatus.Contains(status))
            {
                r.Status = "INVALID_STATUS";
                r.Description = $"Invalid status [{status}]. Valid statuses are: {string.Join(", ", validStatus)}";
                return r;
            }
            
            var result = await repository.UpdateOrganizationStatus(status, statusReason);
            r.Organization = result;

            // x012 ข้อ 9 : disable/enable org เองไม่เคลียร์ cache ของ user ในนั้นเลย (ต่างจาก
            // UpdateUserStatusById ที่เคลียร์ของ user ตัวเองทุกครั้ง) ทำให้ auth middleware ยังอ่านค่า
            // status เดิมจาก Redis ได้นานถึง 5 นาทีหลัง org ถูก disable/enable — เคลียร์ของทุก user
            // ใน org นี้ไปเลยให้มีผลทันที
            _orgUserRepo.SetCustomOrgId(orgId);
            var orgUsers = _orgUserRepo.GetUsers(new VMOrganizationUser());
            foreach (var u in orgUsers)
            {
                if (string.IsNullOrEmpty(u.UserName)) continue;
                var key = $"#{orgId}:VerifyUser:#{u.UserName}";
                _ = _redis.DeleteAsync(key);
            }

            return r;
        }

        public MVPresignedUrl GetLogoImageUploadPresignedUrl(string orgId)
        {
            var type = "png";
            var sec = "logo";

            var bucket = Environment.GetEnvironmentVariable("STORAGE_BUCKET")!;
            var objectName = $"{Environment.GetEnvironmentVariable("ENV_GROUP")}/{orgId}/Organization/{orgId}.{sec}.{type}";
            var validFor = TimeSpan.FromMinutes(15);
            var contentType = $"image/{type}";

            var url = _storageUtil.GenerateUploadUrl(bucket, objectName, validFor, contentType);
            var previewUrl = _storageUtil.GenerateDownloadUrl(objectName, validFor, contentType);

            var result = new MVPresignedUrl()
            {
                Status = "SUCCESS",
                Description = "",
                PresignedUrl = url,
                ObjectName = objectName,
                ImagePath = objectName,
                PreviewUrl = previewUrl,
            };

            return result;
        }

        public MVOrganizationUser AddUserToOrganization(string orgId, MOrganizationUser user)
        {
            //Improvement(validation) : Added validation here

            repository!.SetCustomOrgId(orgId);
            var r = new MVOrganizationUser();

            var f1 = userService.IsUserNameExist(orgId, user!.UserName!);
            if (!f1)
            {
                r.Status = "USER_NAME_NOTFOUND";
                r.Description = $"User name not found [{user.UserName}] !!!";

                return r;
            }

            var f2 = userService.IsUserIdExist(orgId, user!.UserId!);
            if (!f2)
            {
                r.Status = "USER_ID_NOTFOUND";
                r.Description = $"User ID not found [{user.UserId}] !!!";

                return r;
            }

            var f3 = IsUserNameExist(orgId, user!.UserName!);
            if (f3)
            {
                r.Status = "USER_DUPLICATE";
                r.Description = $"User [{user.UserName}] already in organization !!!";

                return r;
            }

            var result = repository!.AddUserToOrganization(user);

            r.Status = "OK";
            r.Description = "Success";
            r.OrgUser = result;

            return r;
        }

        public MVOrganizationUser VerifyUserInOrganization(string orgId, string userName)
        {
            repository!.SetCustomOrgId(orgId);
            _orgUserRepo.SetCustomOrgId(orgId);

            var u = userService.GetUserByName(orgId, userName);
            if (u == null)
            {
                var o = new MVOrganizationUser()
                {
                    Status = "NOTFOUND",
                    Description = $"User [{userName}] not found !!!"
                };

                return o;
            }

            //User _orgUserRepo instead
            var m = _orgUserRepo!.GetUserInOrganization(userName);
            if (m == null)
            {
                var o = new MVOrganizationUser()
                {
                    Status = "NOTFOUND_USER_IN_ORG",
                    Description = $"User [{userName}] has not been added to the organization [{orgId}] !!!",
                };

                return o;
            }

            if (m.UserStatus != "Active")
            {
                var o = new MVOrganizationUser()
                {
                    Status = "NOT_ACTIVE_STATUS_USER",
                    Description = $"User [{userName}] has status [{m.UserStatus}] in the organization [{orgId}] !!!",
                };

                return o;
            }

            //null/empty ถือว่า Active เพื่อไม่กระทบ data เก่า
            if (!string.IsNullOrEmpty(m.OrgStatus) && m.OrgStatus != "Active")
            {
                var o = new MVOrganizationUser()
                {
                    Status = "NOT_ACTIVE_STATUS_ORGANIZATION",
                    Description = $"Organization [{orgId}] has status [{m.OrgStatus}] !!!",
                };

                return o;
            }

            var mv = new MVOrganizationUser()
            {
                User = u,
                OrgUser = m,
                Status = "OK",
                Description = "Success",
            };

            return mv;
        }

        public IEnumerable<NameValue> GetAllowChannelNames(string orgId)
        {
            repository!.SetCustomOrgId(orgId);

            var channels = new NameValue[]
            {
                new() { Name = "Company Website", Value = "https://" },
                new() { Name = "LINE", Value = "" },
                new() { Name = "Instragram", Value = "" },
                new() { Name = "Facebook", Value = "" },
                new() { Name = "Tiktok", Value = "" },
                new() { Name = "Youtube", Value = "" },
            };

            return channels;
        }

        public IEnumerable<NameValue> GetAllowAddressTypeNames(string orgId)
        {
            repository!.SetCustomOrgId(orgId);

            var addresses = new NameValue[]
            {
                new() { Name = "Default Address", Value = "" },
                new() { Name = "Billing Address", Value = "" },
                new() { Name = "Delivery Address", Value = "" },
            };

            return addresses;
        }

        public async Task<MVOrganizationPolicy> GetOrganizationPolicy(string orgId)
        {
            repository!.SetCustomOrgId(orgId);

            var r = new MVOrganizationPolicy()
            {
                Status = "OK",
                Description = "Success",
            };

            var cacheKey = CacheHelper.CreateOrganizationPolicyKey(orgId);
            var cached = await _redis.GetObjectAsync<MOrganizationPolicy>(cacheKey);
            if (cached != null)
            {
                r.OrganizationPolicy = cached;
                return r;
            }

            var result = await repository!.GetOrganizationPolicy();
            result ??= new MOrganizationPolicy { OrgId = orgId, Id = null, CreatedDate = null };

            await _redis.SetObjectAsync(cacheKey, result, TimeSpan.FromHours(24));

            r.OrganizationPolicy = result;
            return r;
        }

        public async Task<MVOrganizationPolicy> SetOrganizationPolicy(string orgId, MOrganizationPolicy policy)
        {
            repository!.SetCustomOrgId(orgId);

            var r = new MVOrganizationPolicy()
            {
                Status = "OK",
                Description = "Success",
            };

            var result = await repository!.UpsertOrganizationPolicy(policy);

            var cacheKey = CacheHelper.CreateOrganizationPolicyKey(orgId);
            await _redis.DeleteAsync(cacheKey);

            r.OrganizationPolicy = result;
            return r;
        }

        public async Task<MVIpPolicyCheck> CheckIpBlacklist(string orgId, string clientIp, bool isApi)
        {
            var r = new MVIpPolicyCheck()
            {
                Status = "OK",
                Description = "Success",
                ClientIp = clientIp,
                IsBlacklisted = false,
            };

            if (string.IsNullOrEmpty(orgId))
            {
                return r;
            }

            var policyResult = await GetOrganizationPolicy(orgId);
            var policy = policyResult.OrganizationPolicy;

            var whitelist = isApi ? policy?.ApiWhitelistIps : policy?.WebWhitelistIps;
            var blacklist = isApi ? policy?.ApiBlacklistIps : policy?.WebBlacklistIps;

            r.WhitelistIps = whitelist;
            r.BlacklistIps = blacklist;

            if (!string.IsNullOrWhiteSpace(whitelist) && !IpMatchUtils.IsIpInList(clientIp, whitelist))
            {
                r.IsBlacklisted = true;
                r.Status = "IP_NOT_WHITELISTED";
                r.Description = $"Client IP [{clientIp}] is not in the whitelist.";
                return r;
            }

            if (!string.IsNullOrWhiteSpace(blacklist) && IpMatchUtils.IsIpInList(clientIp, blacklist))
            {
                r.IsBlacklisted = true;
                r.Status = "IP_BLACKLISTED";
                r.Description = $"Client IP [{clientIp}] is in the blacklist.";
                return r;
            }

            return r;
        }
    }
}