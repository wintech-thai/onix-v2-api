using System.Diagnostics.CodeAnalysis;

namespace Its.Onix.Api.ViewsModels
{
    [ExcludeFromCodeCoverage]
    public class VMUser : VMQueryBase
    {
        public string? FullTextSearch { get; set; }
        public bool? HasOrganizations { get; set; }
    }
}
