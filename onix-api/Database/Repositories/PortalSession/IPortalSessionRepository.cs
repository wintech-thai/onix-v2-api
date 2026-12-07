using Its.Onix.Api.Models;
using Its.Onix.Api.ViewsModels;

namespace Its.Onix.Api.Database.Repositories
{
    public interface IPortalSessionRepository
    {
        public void SetCustomOrgId(string customOrgId);
        public Task<MPortalSession> AddPortalSession(MPortalSession portalSession);
        public Task<List<MPortalSession>> GetPortalSessions(VMPortalSession param);
        public Task<int> GetPortalSessionCount(VMPortalSession param);
        public Task<List<VMPortalSessionDailyStat>> GetPortalSessionDailyStats(VMPortalSession param);
        public Task<MPortalSession?> GetPortalSessionById(string portalSessionId);
        public Task<MPortalSession?> UpdatePortalSessionStatusById(string portalSessionId, string status, string? statusDesc, string? userName = null, string? googleClaimsJson = null);
        public Task<MPortalSession?> RejectPortalSessionById(string portalSessionId, string reason);
    }
}
