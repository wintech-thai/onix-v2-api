using System.ComponentModel.DataAnnotations.Schema;
using System.ComponentModel.DataAnnotations;
using IndexAttribute = Microsoft.EntityFrameworkCore.IndexAttribute;
using System.Diagnostics.CodeAnalysis;

namespace Its.Onix.Api.Models
{
    [ExcludeFromCodeCoverage]
    [Table("PortalSessions")]
    [Index(nameof(OrgId))]
    public class MPortalSession
    {
        [Key]
        [Column("portal_session_id")]
        public Guid? PortalSessionId { get; set; }

        [Column("org_id")]
        public string? OrgId { get; set; }

        [Column("portal_page_code")]
        public string? PortalPageCode { get; set; } /* Code ของ Portal Page ที่ session นี้เกิดขึ้น */

        [Column("auth_method")]
        public string? AuthMethod { get; set; } /* denormalized จาก PortalPage.AuthMethod ตอน add session เพื่อเอาไว้แสดง badge */

        [Column("realm_name")]
        public string? RealmName { get; set; } /* denormalized จาก PortalPage.RealmId ตอน add session (เก็บเป็นประวัติ ไม่ live join) */

        [Column("mac_address")]
        public string? MacAddress { get; set; } /* ส่งมาทาง parameter จาก Mikrotik ตอน add session, ไม่มีส่งมาก็ blank ไปก่อน */

        [Column("user_name")]
        public string? UserName { get; set; } /* stamp ตอน login เสร็จ ไม่ว่าสำเร็จหรือไม่ */

        [Column("parameters_json", TypeName = "text")]
        public string? ParametersJson { get; set; } /* เก็บ parameter ทั้งหมดที่ส่งเข้ามาทางหน้า portal แบบ dynamic (form/query) */

        [Column("status")]
        public string? Status { get; set; } /* Pending, Failed, Authorized, Rejected */

        [Column("status_desc")]
        public string? StatusDesc { get; set; } /* เหตุผล เช่น ตอน Failed เพราะ api key ไม่ถูก */

        [Column("google_claims_json", TypeName = "text")]
        public string? GoogleClaimsJson { get; set; } /* claims จาก Google id_token */

        [Column("created_date")]
        public DateTime? CreatedDate { get; set; }

        [Column("login_date")]
        public DateTime? LoginDate { get; set; } /* stamp ตอน status เปลี่ยนเป็น Authorized */

        [Column("expired_date")]
        public DateTime? ExpiredDate { get; set; } /* คำนวณตอน add session จาก PortalPage.ExpireMinute */

        public MPortalSession()
        {
            PortalSessionId = Guid.NewGuid();
            CreatedDate = DateTime.UtcNow;
            Status = "Pending";
        }
    }
}
