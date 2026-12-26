using System.ComponentModel.DataAnnotations.Schema;
using System.ComponentModel.DataAnnotations;
using IndexAttribute = Microsoft.EntityFrameworkCore.IndexAttribute;
using System.Diagnostics.CodeAnalysis;

namespace Its.Onix.Api.Models
{
    [ExcludeFromCodeCoverage]
    [Table("Merchants")]

    [Index(nameof(OrgId))]
    [Index(nameof(RiskPolicyId))]
    public class MMerchant : IOrgEntity
    {
        [Key]
        [Column("merchant_id")]
        public Guid? Id { get; set; }

        [Column("org_id")]
        public string? OrgId { get; set; }

        [Column("code")]
        public string? Code { get; set; }

        [Column("name")]
        public string? Name { get; set; }

        [Column("description")]
        public string? Description { get; set; }

        [Column("contact_email")]
        public string? ContactEmail { get; set; }

        [Column("tags")]
        public string? Tags { get; set; }

        [Column("contact_phone")]
        public string? ContactPhone { get; set; }

        [Column("payin_fee_pct")]
        public double? PayinFeePct { get; set; }

        [Column("payout_fee_pct")]
        public double? PayoutFeePct { get; set; }

        [Column("payin_min_amount")]
        public double? PayinMinAmount { get; set; }

        [Column("payin_max_amount")]
        public double? PayinMaxAmount { get; set; }

        [Column("payout_min_amount")]
        public double? PayoutMinAmount { get; set; }

        [Column("payout_max_amount")]
        public double? PayoutMaxAmount { get; set; }

        [Column("payout_partial_count_limit_p2p")]
        public int? PayoutPartialCountLimitP2P { get; set; } /* ยอมให้ตัดจ่าย partial ได้มากสุดกี่ครั้ง */

        [Column("payout_not_match_action_p2p")]
        public string? PayoutNotMatchActionP2P { get; set; } /* (UseNative, Rejected) action ที่จะทำเมื่อ payin ไม่ match payout */

        [Column("payout_selection_type_p2p")]
        public string? PayoutSelectionTypeP2P { get; set; } /* (AllowAll, AllowForSameMerchant, NotAllow) ใครเอา payout ของ merchant นี้ไปจับคู่ P2P ได้บ้าง, null/empty = AllowAll */


        [Column("Status")]
        public string? Status { get; set; } //Active, Pending, Disabled

        [Column("status_reason")]
        public string? StatusReason { get; set; } //เหตุผลล่าสุดของการเปลี่ยน Status (เช่น เหตุผลตอน Disable)

        [Column("bank_account_selection_policy")]
        public string? BankAccountSelectionPolicy { get; set; } //(DailyBalance, DailyCount, LastPayIn) ใช้ sort bank account ตอนสร้าง QR, null = ไม่ sort

        [Column("discard_cent")]
        public bool DiscardCent { get; set; } //หักเศษสตางค์มาเป็น ค่าธรรมเนียม

        [Column("include_global_bank_account")]
        public bool IncludeGlobalBankAccount { get; set; } //true = สามารถใช้ global pay-in bank account ได้ตอนสร้าง QR

        [Column("payin_bank_custody_type")]
        public string? PayInBankCustodyType { get; set; } //(MerchantOwn, PlatformOwn) กำหนดได้แค่ตอน Add เท่านั้น, null = merchant เก่าก่อนมี field นี้ ให้ถือเป็น PlatformOwn

        [Column("payin_fee_wallet_source")]
        public string? PayInFeeWalletSource { get; set; } //(PointWallet, MerchantWallet) หักค่าธรรมเนียม payin จาก wallet ไหน, null = MerchantWallet, เปลี่ยนได้ทีหลัง แต่ถ้า PayInBankCustodyType=MerchantOwn ต้องเป็น PointWallet เท่านั้น

        [Column("payout_fee_wallet_source")]
        public string? PayOutFeeWalletSource { get; set; } //(PointWallet, MerchantWallet) หักค่าธรรมเนียม payout จาก wallet ไหน, null = MerchantWallet, เปลี่ยนได้ทีหลัง แต่ถ้า PayInBankCustodyType=MerchantOwn ต้องเป็น PointWallet เท่านั้น

        [Column("payment_gateway_id")]
        public Guid? PaymentGatewayId { get; set; } //ผูกกับ MPaymentGateway สำหรับไว้เติม Point, null = ยังไม่ได้ผูก

        [Column("whitelist_bank_account_names")]
        public string? WhitelistBankAccountNames { get; set; } //serialize มาจาก List<string> WhitelistBankAccountNamesArr ห้าม return ออกไปตรง ๆ

        //System fields
        [Column("created_date")]
        public DateTime? CreatedDate { get; set; }

        [Column("random_decimal")]
        public bool? RandomDecimal { get; set; }

        [Column("payin_daily_tx_amount_limit")]
        public decimal? PayinDailyTxAmountLimit { get; set; }

        [Column("payin_daily_tx_count_limit")]
        public decimal? PayinDailyTxCountLimit { get; set; }

        [Column("payin_expire_minute")]
        public int? PayinExpireMinute { get; set; }

        [Column("risk_policy_id")]
        public Guid? RiskPolicyId { get; set; }


        [NotMapped]
        public List<string>? WhitelistBankAccountNamesArr { get; set; } //deserialize มาจาก WhitelistBankAccountNames

        [NotMapped]
        public int? PayInBankAccountCount { get; set; }

        [NotMapped]
        public int? PayOutBankAccountCount { get; set; }

        [NotMapped]
        public decimal? CurrentBalance { get; set; }

        [NotMapped]
        public decimal? CurrentPointBalance { get; set; } //ยอดคงเหลือใน Point Wallet

        [NotMapped]
        public decimal? CurrentPayinDailyTxAmount { get; set; }

        [NotMapped]
        public decimal? CurrentPayinDailyTxCount { get; set; }

        public MMerchant()
        {
            Id = Guid.NewGuid();
            CreatedDate = DateTime.UtcNow;
            RandomDecimal = true;
            IncludeGlobalBankAccount = true;
            PayinExpireMinute = 30; //Default 30 minutes
            PayoutPartialCountLimitP2P = 5;
            PayoutNotMatchActionP2P = "UseNative";
            PayoutSelectionTypeP2P = "AllowAll";
        }
    }
}
