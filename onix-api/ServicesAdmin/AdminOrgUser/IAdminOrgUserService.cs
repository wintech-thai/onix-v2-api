using Its.Onix.Api.Models;
using Its.Onix.Api.ModelsViews;
using Its.Onix.Api.ViewsModels;

namespace Its.Onix.Api.Services
{
    public interface IAdminOrgUserService
    {
        public Task<IEnumerable<MUser>> GetUsers(VMUser param);
        public Task<int> GetUserCount(VMUser param);
        public Task<IEnumerable<MOrganizationUser>> GetUserOrganizations(string userName);
        public Task<MVUser> DeleteUserEverywhere(string userName);
    }
}
