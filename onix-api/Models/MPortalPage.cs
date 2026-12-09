using System.ComponentModel.DataAnnotations.Schema;
using System.ComponentModel.DataAnnotations;
using IndexAttribute = Microsoft.EntityFrameworkCore.IndexAttribute;
using System.Diagnostics.CodeAnalysis;

namespace Its.Onix.Api.Models
{
    [ExcludeFromCodeCoverage]
    [Table("PortalPages")]
    [Index(nameof(OrgId))]
    [Index(nameof(OrgId), nameof(Code), IsUnique = true, Name = "PortalPage_Org_Code_Unique")]
    public class MPortalPage
    {
        [Key]
        [Column("portal_page_id")]
        public Guid? PortalPageId { get; set; }

        [Column("org_id")]
        public string? OrgId { get; set; }

        [Column("code")]
        public string? Code { get; set; }

        [Column("auth_method")]
        public string? AuthMethod { get; set; } /* Google, Native */

        [Column("theme")]
        public string? Theme { get; set; } /* Default - system theme เลือกตอนไม่ได้ใช้ custom theme */

        [Column("theme_id")]
        public Guid? ThemeId { get; set; } /* FK ไปยัง PortalPageThemes เมื่อเลือกใช้ custom theme */

        //ได้จาก left outer join กับ PortalPageThemes ตอน query เสมอ (ไม่ denormalize)
        [NotMapped]
        public string? ThemeName { get; set; }

        [Column("is_default")]
        public bool? IsDefault { get; set; }

        [Column("is_enabled")]
        public bool? IsEnabled { get; set; }

        [Column("api_key_id")]
        public Guid? ApiKeyId { get; set; } /* FK ไปยัง ApiKeys.key_id ไม่ได้เก็บค่า key จริงไว้ที่นี่ */

        [Column("api_code")]
        public string? ApiCode { get; set; } /* denormalized จาก ApiKeys.key_name เอาไว้แสดงเฉย ๆ */

        [Column("realm_id")]
        public Guid? RealmId { get; set; }

        //ได้จาก left outer join กับ PortalRealms ตอน query เสมอ (ไม่ denormalize) เปลี่ยนชื่อ realm แล้วค่านี้เปลี่ยนตามทันที
        [NotMapped]
        public string? RealmName { get; set; }

        //เช่นเดียวกับ RealmName - ใช้แค่แสดงผลในหน้า list ว่า realm นี้ allow all users หรือไม่
        [NotMapped]
        public string? RealmAuthType { get; set; }

        [NotMapped]
        public bool? RealmAllowAllAuthUsers { get; set; }

        [Column("language")]
        public string? Language { get; set; } /* Thai, English - null/empty ของเก่าให้มองเป็น Thai */

        [Column("redirect_url_mode")]
        public string? RedirectUrlMode { get; set; } /* Direct, Parameter */

        [Column("redirect_url_value")]
        public string? RedirectUrlValue { get; set; } /* Direct: URL ตรงๆ, Parameter: ชื่อ parameter ที่ Mikrotik ส่งมา */

        [Column("redirect_html_template")]
        public string? RedirectHtmlTemplate { get; set; } /* ถ้ามีค่านี้ ใช้แทน RedirectUrlMode/RedirectUrlValue */

        [Column("expire_minute")]
        public int? ExpireMinute { get; set; } /* อายุ session ที่ login ผ่าน portal นี้ (นาที) */

        [Column("created_date")]
        public DateTime? CreatedDate { get; set; }

        public MPortalPage()
        {
            PortalPageId = Guid.NewGuid();
            CreatedDate = DateTime.UtcNow;
            IsEnabled = true;
            IsDefault = false;
            ExpireMinute = 60;
        }
    }
}
