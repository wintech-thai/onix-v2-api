using Its.Onix.Api.Models;
using Its.Onix.Api.ViewsModels;
using LinqKit;
using Microsoft.EntityFrameworkCore;

namespace Its.Onix.Api.Database.Repositories
{
    public class AdminOrgUserRepository : BaseRepository, IAdminOrgUserRepository
    {
        public AdminOrgUserRepository(IDataContext ctx)
        {
            context = ctx;
        }

        public IQueryable<MUser> GetSelection()
        {
            var query = context!.Users!
                .Where(u => !context.AdminUsers!.Any(au => au.UserName == u.UserName))
                .Select(u => new MUser
                {
                    UserId = u.UserId,
                    UserName = u.UserName,
                    UserEmail = u.UserEmail,
                    Name = u.Name,
                    LastName = u.LastName,
                    PhoneNumber = u.PhoneNumber,
                    SecondaryEmail = u.SecondaryEmail,
                    Timezone = u.Timezone,
                    IsOrgInitialUser = u.IsOrgInitialUser,
                    UserCreatedDate = u.UserCreatedDate,
                    OrgCount = context.OrganizationUsers!.Count(ou => ou.UserName == u.UserName),
                });

            return query;
        }

        private ExpressionStarter<MUser> UserPredicate(VMUser param)
        {
            var pd = PredicateBuilder.New<MUser>(true);

            if ((param.FullTextSearch != "") && (param.FullTextSearch != null))
            {
                var fullTextPd = PredicateBuilder.New<MUser>();
                fullTextPd = fullTextPd.Or(p => p.UserEmail!.Contains(param.FullTextSearch));
                fullTextPd = fullTextPd.Or(p => p.UserName!.Contains(param.FullTextSearch));
                fullTextPd = fullTextPd.Or(p => p.Name!.Contains(param.FullTextSearch));
                fullTextPd = fullTextPd.Or(p => p.LastName!.Contains(param.FullTextSearch));

                pd = pd.And(fullTextPd);
            }

            if (param.HasOrganizations.HasValue)
            {
                pd = param.HasOrganizations.Value ? pd.And(p => p.OrgCount > 0) : pd.And(p => p.OrgCount == 0);
            }

            return pd;
        }

        public async Task<IEnumerable<MUser>> GetUsersLeftJoin(VMUser param)
        {
            var limit = 0;
            var offset = 0;

            if (param.Offset > 0)
            {
                offset = param.Offset - 1;
            }

            if (param.Limit > 0)
            {
                limit = param.Limit;
            }

            var predicate = UserPredicate(param);
            var arr = await GetSelection().Where(predicate).OrderByDescending(e => e.UserCreatedDate).Skip(offset).Take(limit).ToListAsync();

            return arr;
        }

        public async Task<int> GetUserCountLeftJoin(VMUser param)
        {
            var predicate = UserPredicate(param);
            var cnt = await GetSelection().Where(predicate).CountAsync();

            return cnt;
        }

        public async Task<MUser?> GetUserByName(string userName)
        {
            var result = await GetSelection().Where(x => x.UserName!.Equals(userName)).FirstOrDefaultAsync();

            return result;
        }

        public async Task<bool> DeleteUserEverywhere(string userName)
        {
            var user = await context!.Users!.Where(x => x.UserName!.Equals(userName)).FirstOrDefaultAsync();
            if (user == null)
            {
                return false;
            }

            var orgUsers = await context.OrganizationUsers!.Where(x => x.UserName!.Equals(userName)).ToListAsync();
            context.OrganizationUsers!.RemoveRange(orgUsers);
            context.Users!.Remove(user);
            await context.SaveChangesAsync();

            return true;
        }
    }
}
