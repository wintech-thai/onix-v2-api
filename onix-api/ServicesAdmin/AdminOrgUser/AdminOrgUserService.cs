using Its.Onix.Api.Models;
using Its.Onix.Api.Database.Repositories;
using Its.Onix.Api.ModelsViews;
using Its.Onix.Api.ViewsModels;

namespace Its.Onix.Api.Services
{
    public class AdminOrgUserService : BaseService, IAdminOrgUserService
    {
        private readonly IAdminOrgUserRepository repository;
        private readonly IOrganizationUserRepository orgUserRepository;

        public AdminOrgUserService(
            IAdminOrgUserRepository repo,
            IOrganizationUserRepository orgUserRepo) : base()
        {
            repository = repo;
            orgUserRepository = orgUserRepo;
        }

        public async Task<IEnumerable<MUser>> GetUsers(VMUser param)
        {
            var result = await repository.GetUsersLeftJoin(param);
            return result;
        }

        public async Task<int> GetUserCount(VMUser param)
        {
            var result = await repository.GetUserCountLeftJoin(param);
            return result;
        }

        //ใช้ GetSelection() ของ OrganizationUserRepository ที่ join Organization/CustomRole มาแล้ว แค่ filter ด้วย UserName แทน OrgCustomId
        public Task<IEnumerable<MOrganizationUser>> GetUserOrganizations(string userName)
        {
            var result = orgUserRepository.GetOrganizationsByUserName(userName);
            return Task.FromResult(result);
        }

        public async Task<MVUser> DeleteUserEverywhere(string userName)
        {
            var r = new MVUser()
            {
                Status = "OK",
                Description = "Success",
            };

            var user = await repository.GetUserByName(userName);
            if (user == null)
            {
                r.Status = "USERNAME_NOT_FOUND_DB";
                r.Description = $"Unable to find user name [{userName}] in DB!!!";

                return r;
            }

            var deleted = await repository.DeleteUserEverywhere(userName);
            if (!deleted)
            {
                r.Status = "DELETE_FAILED";
                r.Description = $"Unable to delete user name [{userName}]!!!";

                return r;
            }

            r.User = user;
            return r;
        }
    }
}
