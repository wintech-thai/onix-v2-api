using Its.Onix.Api.Models;
using Its.Onix.Api.ViewsModels;

namespace Its.Onix.Api.Database.Repositories
{
    public interface IAdminOrgUserRepository
    {
        public Task<IEnumerable<MUser>> GetUsersLeftJoin(VMUser param);
        public Task<int> GetUserCountLeftJoin(VMUser param);
        public Task<MUser?> GetUserByName(string userName);
        public Task<bool> DeleteUserEverywhere(string userName);
    }
}
