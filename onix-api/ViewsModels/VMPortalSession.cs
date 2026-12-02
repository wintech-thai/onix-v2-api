using System.Diagnostics.CodeAnalysis;

namespace Its.Onix.Api.ViewsModels
{
    [ExcludeFromCodeCoverage]
    public class VMPortalSession : VMQueryBase
    {
        public string? FullTextSearch { get; set; }
        public string? Status { get; set; }
        public string? PortalPageCode { get; set; }
        public DateTime? DateFrom { get; set; }
        public DateTime? DateTo { get; set; }

        // cross-tenant org filter, resolved tenant name -> OrgIds on the frontend
        public List<string>? OrgIds { get; set; }
    }

    [ExcludeFromCodeCoverage]
    public class VMPortalSessionDailyStat
    {
        public DateTime Date { get; set; }
        public string? Status { get; set; }
        public int Count { get; set; }
    }
}
