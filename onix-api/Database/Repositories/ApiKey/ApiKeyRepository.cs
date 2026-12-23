using Its.Onix.Api.Models;
using Its.Onix.Api.ViewsModels;
using Microsoft.EntityFrameworkCore;
using LinqKit;

namespace Its.Onix.Api.Database.Repositories
{
    public class ApiKeyRepository : BaseRepository, IApiKeyRepository
    {
        public ApiKeyRepository(IDataContext ctx)
        {
            context = ctx;
        }

        public Task<MApiKey> GetApiKey(string apiKey)
        {
            var result = GetSelection().Where(x => x.OrgId!.Equals(orgId) && x.ApiKey!.Equals(apiKey)).FirstOrDefaultAsync();
            return result!;
        }

        public Task<MApiKey> GetApiKeyByName(string keyName)
        {
            //TODO : Use GetSelection() instead
            var result = context!.ApiKeys!.Where(x => x.OrgId!.Equals(orgId) && x.KeyName!.Equals(keyName)).FirstOrDefaultAsync();
            return result!;
        }

        public MApiKey AddApiKey(MApiKey apiKey)
        {
            apiKey.KeyId = Guid.NewGuid();
            apiKey.KeyCreatedDate = DateTime.UtcNow;
            apiKey.OrgId = orgId;

            context!.ApiKeys!.Add(apiKey);
            context.SaveChanges();

            //Detach กัน caller ไปแก้ field ของ entity ตัวนี้ทีหลัง แล้วโดน save รอบถัดไปในคำขอเดียวกันเขียนทับโดยไม่ตั้งใจ
            context.Entry(apiKey).State = Microsoft.EntityFrameworkCore.EntityState.Detached;

            return apiKey;
        }

        public MApiKey? DeleteApiKeyById(string keyId)
        {
            Guid id = Guid.Parse(keyId);

            var r = context!.ApiKeys!.Where(x => x.OrgId!.Equals(orgId) && x.KeyId.Equals(id)).FirstOrDefault();
            if (r != null)
            {
                context!.ApiKeys!.Remove(r);
                context.SaveChanges();
            }

            return r;
        }

        private ExpressionStarter<MApiKey> ApiKeyPredicate(VMApiKey param)
        {
            var pd = PredicateBuilder.New<MApiKey>();

            pd = pd.And(p => p.OrgId!.Equals(orgId));

            if ((param.KeyType != null) && (param.KeyType != ""))
            {
                var keyTypePd = PredicateBuilder.New<MApiKey>();
                keyTypePd = keyTypePd.Or(p => p.KeyType!.Equals(param.KeyType));

                pd = pd.And(keyTypePd);
            }

            if ((param.KeyTypeSet != null) && (param.KeyTypeSet != ""))
            {
                var types = param.KeyTypeSet.Split(',').Select(s => s.Trim()).Where(s => s != "").ToList();
                if (types.Count > 0)
                {
                    var keyTypeSetPd = PredicateBuilder.New<MApiKey>();
                    keyTypeSetPd = keyTypeSetPd.Or(p => p.KeyType != null && types.Contains(p.KeyType));
                    pd = pd.And(keyTypeSetPd);
                }
            }

            if ((param.FullTextSearch != "") && (param.FullTextSearch != null))
            {
                var fullTextPd = PredicateBuilder.New<MApiKey>();
                fullTextPd = fullTextPd.Or(p => p.KeyDescription!.Contains(param.FullTextSearch));
                fullTextPd = fullTextPd.Or(p => p.KeyName!.Contains(param.FullTextSearch));
                fullTextPd = fullTextPd.Or(p => p.RolesList!.Contains(param.FullTextSearch));

                pd = pd.And(fullTextPd);
            }

            return pd;
        }

        public IQueryable<MApiKey> GetSelection()
        {
            var query =
                from ak in context!.ApiKeys

                join cr in context.CustomRoles!
                    on ak.CustomRoleId equals cr.RoleId.ToString() into joinedRole
                from role in joinedRole.DefaultIfEmpty()

                join org in context.Organizations!
                    on ak.OrgId equals org.OrgCustomId! into organizations
                from organization in organizations.DefaultIfEmpty()

                select new { ak, role, organization };  // <-- ให้ query ตรงนี้ยังเป็น IQueryable
            return query.Select(x => new MApiKey
            {
                KeyId = x.ak.KeyId,
                ApiKey = x.ak.ApiKey,
                OrgId = x.ak.OrgId,
                KeyName = x.ak.KeyName,
                KeyCreatedDate = x.ak.KeyCreatedDate,
                KeyExpiredDate = x.ak.KeyExpiredDate,
                KeyDescription = x.ak.KeyDescription,
                KeyType = x.ak.KeyType,
                KeyStatus = x.ak.KeyStatus,
                RolesList = x.ak.RolesList,
                CustomRoleId = x.ak.CustomRoleId,
                CustomRoleName = x.role.RoleName,
                CustomRoleDesc = x.role.RoleDescription,
                OrgType = x.organization.OrgType,
                OrgStatus = x.organization.Status,
            });
        }

        public async Task<IEnumerable<MApiKey>> GetApiKeys(VMApiKey param)
        {
            var limit = 0;
            var offset = 0;

            //Param will never be null
            if (param.Offset > 0)
            {
                //Convert to zero base
                offset = param.Offset-1;
            }

            if (param.Limit > 0)
            {
                limit = param.Limit;
            }

            var predicate = ApiKeyPredicate(param!);
            var arr = await GetSelection().Where(predicate)
                .OrderByDescending(e => e.KeyCreatedDate)
                .Skip(offset)
                .Take(limit)
                .ToListAsync();

            return arr;
        }

        public Task<MApiKey> GetApiKeyById(string keyId)
        {
            Guid id = Guid.Parse(keyId);
            var result = GetSelection().Where(x => x.OrgId!.Equals(orgId) && x.KeyId!.Equals(id)).FirstOrDefaultAsync();

            return result!;
        }

        public async Task<int> GetApiKeyCount(VMApiKey param)
        {
            var predicate = ApiKeyPredicate(param);
            var cnt = await context!.ApiKeys!.Where(predicate).CountAsync();

            return cnt;
        }

        public MApiKey? UpdateApiKeyById(string keyId, MApiKey apiKey)
        {
            Guid id = Guid.Parse(keyId);
            var result = context!.ApiKeys!.Where(x => x.OrgId!.Equals(orgId) && x.KeyId!.Equals(id)).FirstOrDefault();

            if (result != null)
            {
                result.KeyDescription = apiKey.KeyDescription;
                result.RolesList = apiKey.RolesList;
                result.KeyExpiredDate = apiKey.KeyExpiredDate;
                result.CustomRoleId = apiKey.CustomRoleId;

                context!.SaveChanges();

                //Detach ด้วยเหตุผลเดียวกับ AddApiKey
                context.Entry(result).State = Microsoft.EntityFrameworkCore.EntityState.Detached;
            }

            return result!;
        }

        public MApiKey? UpdateApiKeyStatusById(string keyId, string status)
        {
            Guid id = Guid.Parse(keyId);
            var result = context!.ApiKeys!.Where(x => x.OrgId!.Equals(orgId) && x.KeyId!.Equals(id)).FirstOrDefault();

            if (result != null)
            {
                result.KeyStatus = status;
                context!.SaveChanges();

                //Detach ด้วยเหตุผลเดียวกับ AddApiKey
                context.Entry(result).State = Microsoft.EntityFrameworkCore.EntityState.Detached;
            }

            return result!;
        }
    }
}