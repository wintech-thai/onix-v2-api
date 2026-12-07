using System.ComponentModel.DataAnnotations.Schema;
using System.ComponentModel.DataAnnotations;
using IndexAttribute = Microsoft.EntityFrameworkCore.IndexAttribute;
using System.Diagnostics.CodeAnalysis;

namespace Its.Onix.Api.Models
{
    //ตั้งใจตั้งชื่อกลางๆ ("Portal...") ไม่ผูกกับ auth type ใดโดยเฉพาะ - ใช้ร่วมกันได้ทั้ง Google realm (ตอนนี้) และ Native realm (อนาคต)
    [ExcludeFromCodeCoverage]
    [Table("PortalBlacklistUsers")]
    [Index(nameof(OrgId))]
    [Index(nameof(RealmId))]
    [Index(nameof(RealmId), nameof(UserName), IsUnique = true, Name = "PortalBlacklistUser_Realm_UserName_Unique")]
    public class MPortalBlacklistUser
    {
        [Key]
        [Column("blacklist_user_id")]
        public Guid? BlacklistUserId { get; set; }

        [Column("org_id")]
        public string? OrgId { get; set; }

        [Column("realm_id")]
        public Guid? RealmId { get; set; }

        [Column("user_name")]
        public string? UserName { get; set; }

        [Column("first_name")]
        public string? FirstName { get; set; }

        [Column("last_name")]
        public string? LastName { get; set; }

        [Column("email")]
        public string? Email { get; set; }

        [Column("created_date")]
        public DateTime? CreatedDate { get; set; }

        public MPortalBlacklistUser()
        {
            BlacklistUserId = Guid.NewGuid();
            CreatedDate = DateTime.UtcNow;
        }
    }
}
