namespace Its.Onix.Api.Database;

using Its.Onix.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using System.Diagnostics.CodeAnalysis;

[ExcludeFromCodeCoverage]
public class DataContext : IdentityDbContext<IdentityUser, IdentityRole, string>, IDataContext
{
    protected readonly IConfiguration Configuration;

    public DataContext(IConfiguration configuration, DbContextOptions<DataContext> options) : base(options)
    {
        Configuration = configuration;
    }

    public DbSet<MOrganization>? Organizations { get; set; }
    public DbSet<MApiKey>? ApiKeys { get; set; }
    public DbSet<MPaymentGateway>? PaymentGateways { get; set; }
    public new DbSet<MRole>? Roles { get; set; }
    public new DbSet<MUser>? Users { get; set; }
    public DbSet<MOrganizationUser>? OrganizationUsers { get; set; }
    public DbSet<MSystemVariable>? SystemVariables { get; set; }
    public DbSet<MMasterRef>? MasterRefs { get; set; }
    public DbSet<MInventoryLocation>? InventoryLocations { get; set; }
    public DbSet<MInventoryItem>? InventoryItems { get; set; }
    public DbSet<MCycle>? Cycles { get; set; }
    public DbSet<MItem>? Items { get; set; }
    public DbSet<MItemImage>? ItemImages { get; set; }
    public DbSet<MEntity>? Entities { get; set; }
    public DbSet<MEntityAddress>? EntityAddresses { get; set; }
    public DbSet<MPricingPlan>? PricingPlans { get; set; }
    public DbSet<MPricingPlanItem>? PricingPlanItems { get; set; }
    public DbSet<MScanItem>? ScanItems { get; set; }
    public DbSet<MJob>? Jobs { get; set; }
    public DbSet<MScanItemTemplate>? ScanItemTemplates { get; set; }
    public DbSet<MScanItemAction>? ScanItemActions { get; set; }
    public DbSet<MScanItemFolder>? ScanItemFolders { get; set; }
    public DbSet<MAuditLog>? AuditLogs { get; set; }
    public DbSet<MStat>? Stats { get; set; }
    public DbSet<MPointTx>? PointTxs { get; set; }
    public DbSet<MPointBalance>? PointBalances { get; set; }
    public DbSet<MWallet>? Wallets { get; set; }
    public DbSet<MItemTx>? ItemTxs { get; set; }
    public DbSet<MItemBalance>? ItemBalances { get; set; }
    public DbSet<MLimit>? Limits { get; set; }
    public DbSet<MPointRule>? PointRules { get; set; }
    public DbSet<MPointTrigger>? PointTriggers { get; set; }
    public DbSet<MAccountDoc>? AccountDocs { get; set; }
    public DbSet<MAccountDocItem>? AccountDocItems { get; set; }
    public DbSet<MVoucher>? Vouchers { get; set; }
    public DbSet<MCustomRole>? CustomRoles { get; set; }
    public DbSet<MAgent>? Agents { get; set; }
    public DbSet<MAgentPolicy>? AgentPolicies { get; set; }
    public DbSet<MMerchant>? Merchants { get; set; }
    public DbSet<MBankAccount>? BankAccounts { get; set; }
    public DbSet<MBankAccountMerchant>? BankAccountMerchants { get; set; }
    public DbSet<MPaymentRequest>? PaymentRequests { get; set; }
    public DbSet<MPaymentTransaction>? PaymentTransactions { get; set; }
    public DbSet<MWebhookConfig>? WebhookConfigs { get; set; }
    public DbSet<MFileDocument>? FileDocuments { get; set; }
    public DbSet<MPaymentDocument>? PaymentDocuments { get; set; }
    public DbSet<MConfiguration>? Configurations { get; set; }
    public DbSet<MNotiChannel>? NotiChannels { get; set; }
    public DbSet<MAgentEvent>? AgentEvents { get; set; }
    public DbSet<MFinancialDoc>? FinancialDocs { get; set; }
    public DbSet<MFinancialDocItemExpense>? FinancialDocItemExpenses { get; set; }


    public DbSet<MCaseManagement>? CaseManagements { get; set; }
    public DbSet<MCaseManagementComment>? CaseManagementComments { get; set; }

    public DbSet<MDocumentNumberConfig>? DocumentNumberConfigs { get; set; }
    public DbSet<MAuditTrack>? AuditTracks { get; set; }
    public DbSet<MAuditNotice>? AuditNotices { get; set; }


    public DbSet<MDuplicateRecord>? DuplicateRecords { get; set; }
    public DbSet<MMerchantCurrency>? MerchantCurrencies { get; set; }
    public DbSet<MCurrencyAccount>? CurrencyAccounts { get; set; }
    public DbSet<MCurrencyAccountMerchant>? CurrencyAccountMerchants { get; set; }
    public DbSet<MIoc>? Iocs { get; set; }
    public DbSet<MRiskPolicy>? RiskPolicies { get; set; }
    public DbSet<MOrganizationPolicy>? OrganizationPolicies { get; set; }

    public DbSet<MInventoryDoc>? InventoryDocs { get; set; }
    public DbSet<MInventoryDocItem>? InventoryDocItems { get; set; }

    public DbSet<MServiceRequest>? ServiceRequests { get; set; }

    public DbSet<MPortalPage>? PortalPages { get; set; }
    public DbSet<MPortalSession>? PortalSessions { get; set; }
    public DbSet<MPortalRealm>? Realms { get; set; }
    public DbSet<MPortalRealmUser>? RealmUsers { get; set; }
    public DbSet<MPortalBlacklistUser>? BlacklistUsers { get; set; }
    public DbSet<MPortalPageTheme>? PortalPageThemes { get; set; }

    //=== Admin tables here =====
    public DbSet<MAdminUser>? AdminUsers { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        
        //Admin users tables here
        modelBuilder.Entity<MAdminUser>();

        //Org users tables here
        modelBuilder.Entity<MOrganization>();
        modelBuilder.Entity<MApiKey>();
        modelBuilder.Entity<MRole>();

        modelBuilder.Entity<MUser>(entity =>
        {
            entity.Property(p => p.PhoneNumber).HasMaxLength(16);

            // PostgreSQL CHECK Constraint สำหรับ E.164
            entity.ToTable(t =>
            {
                t.HasCheckConstraint(
                    "CK_User_PhoneNumber_E164",
                    "phone_number ~ '^\\+[1-9][0-9]{7,14}$'"
                );
            });
        });
    
        modelBuilder.Entity<MOrganizationUser>();
        modelBuilder.Entity<MSystemVariable>();
        modelBuilder.Entity<MItem>();
        modelBuilder.Entity<MItemImage>();
        modelBuilder.Entity<MScanItem>();

        modelBuilder.Entity<MScanItemTemplate>()
            .HasIndex(t => new { t.OrgId, t.TemplateName }).IsUnique();

        modelBuilder.Entity<MScanItemAction>()
            .HasIndex(t => new { t.OrgId, t.ActionName }).IsUnique();

        modelBuilder.Entity<MScanItemFolder>()
            .HasIndex(t => new { t.OrgId, t.FolderName }).IsUnique();

        modelBuilder.Entity<MJob>();

        modelBuilder.Entity<MScanItem>()
            .HasIndex(t => new { t.OrgId, t.Serial, t.Pin }).IsUnique();
        modelBuilder.Entity<MScanItem>()
            .HasIndex(t => new { t.OrgId, t.Serial }).IsUnique();

        // code unique ต่อ (OrgId, RefType) ไม่ใช่ทั้ง org
        modelBuilder.Entity<MMasterRef>()
            .HasIndex(t => new { t.OrgId, t.RefType, t.Code }).IsUnique();

        modelBuilder.Entity<MCycle>()
            .HasIndex(t => new { t.OrgId, t.Code }).IsUnique();

        modelBuilder.Entity<MItem>()
            .HasIndex(t => new { t.OrgId, t.Code }).IsUnique();

        modelBuilder.Entity<MItemImage>()
            .HasOne(ii => ii.Item)
            .WithMany(i => i.Images)
            .HasForeignKey(ii => ii.ItemId)
            .HasPrincipalKey(i => i.Id);

        modelBuilder.Entity<MEntity>()
            .HasIndex(t => new { t.OrgId, t.Code }).IsUnique();
        modelBuilder.Entity<MEntity>()
            .HasIndex(t => new { t.OrgId, t.PrimaryEmail }).IsUnique();
        modelBuilder.Entity<MEntity>()
            .HasIndex(t => new { t.OrgId, t.UserName }).IsUnique();

        modelBuilder.Entity<MPricingPlan>()
            .HasIndex(t => new { t.OrgId, t.Code }).IsUnique();

        modelBuilder.Entity<MPricingPlan>()
            .HasOne(pp => pp.Customer)
            .WithMany(cm => cm.PricingPlans)
            .HasForeignKey(pp => pp.CustomerId)
            .HasPrincipalKey(cm => cm.Id);

        modelBuilder.Entity<MPricingPlanItem>()
            .HasOne(pi => pi.PricingPlan)
            .WithMany(i => i.PricingPlanItems)
            .HasForeignKey(pi => pi.PricingPlanId)
            .HasPrincipalKey(i => i.Id);

        modelBuilder.Entity<MAuditLog>();

        modelBuilder.Entity<MStat>();
        modelBuilder.Entity<MStat>()
            .HasIndex(t => new { t.OrgId, t.StatCode, t.BalanceDateKey }).IsUnique();

        modelBuilder.Entity<MPointTx>();
        modelBuilder.Entity<MPointBalance>();
        modelBuilder.Entity<MWallet>();

        modelBuilder.Entity<MItemTx>();
        modelBuilder.Entity<MItemBalance>();

        modelBuilder.Entity<MLimit>();
        modelBuilder.Entity<MLimit>()
            .HasIndex(t => new { t.OrgId, t.StatCode }).IsUnique();

        modelBuilder.Entity<MPointRule>()
            .HasIndex(t => new { t.OrgId, t.RuleName }).IsUnique();
        modelBuilder.Entity<MPointTrigger>()
            .HasIndex(t => new { t.OrgId, t.TriggerName }).IsUnique();

        modelBuilder.Entity<MAccountDoc>()
            .HasIndex(t => new { t.OrgId, t.Code }).IsUnique();

        modelBuilder.Entity<MVoucher>()
            .HasIndex(t => new { t.OrgId, t.VoucherNo }).IsUnique();
        modelBuilder.Entity<MVoucher>()
            .HasIndex(t => new { t.OrgId, t.Barcode }).IsUnique();

        modelBuilder.Entity<MCustomRole>()
            .HasIndex(t => new { t.OrgId, t.RoleName }).IsUnique();

        modelBuilder.Entity<MAgent>()
            .HasIndex(t => new { t.OrgId, t.Code }).IsUnique();

        modelBuilder.Entity<MAgentPolicy>()
            .HasIndex(t => new { t.OrgId, t.Code }).IsUnique();

        modelBuilder.Entity<MMerchant>()
            .HasIndex(t => new { t.Code }).IsUnique();

        modelBuilder.Entity<MMerchant>()
            .HasIndex(t => new { t.Name }).IsUnique();

        modelBuilder.Entity<MBankAccount>()
            .HasIndex(t => new { t.OrgId, t.AccountNumber }).IsUnique();

        modelBuilder.Entity<MBankAccount>()
            .HasIndex(t => new { t.OrgId, t.BankCode, t.AccountName }).IsUnique();

        //modelBuilder.Entity<MPaymentRequest>()
        //    .HasIndex(t => new { t.OrgId, t.RefId }).IsUnique();

        //modelBuilder.Entity<MPaymentTransaction>();
        modelBuilder.Entity<MPaymentTransaction>()
            .HasIndex(t => new { t.JobId }).IsUnique();


        modelBuilder.Entity<MWebhookConfig>()
            .HasIndex(t => new { t.OrgId, t.EventName }).IsUnique();
        modelBuilder.Entity<MWebhookConfig>()
            .HasIndex(t => new { t.MerchantId, t.EventName }).IsUnique();


        modelBuilder.Entity<MFileDocument>()
            .HasIndex(t => new { t.OrgId, t.ObjectStoragePath }).IsUnique();

        modelBuilder.Entity<MPaymentDocument>();

        modelBuilder.Entity<MConfiguration>()
            .HasIndex(t => new { t.OrgId, t.ConfigType }).IsUnique();

        modelBuilder.Entity<MNotiChannel>()
            .HasIndex(t => new { t.OrgId, t.ChannelName }).IsUnique();

        modelBuilder.Entity<MAgentEvent>();

        modelBuilder.Entity<MCaseManagement>()
            .HasIndex(t => new { t.OrgId, t.Ref }).IsUnique();

        modelBuilder.Entity<MCaseManagementComment>();

        modelBuilder.Entity<MFinancialDoc>()
            .HasIndex(t => new { t.OrgId, t.DocumentNo }).IsUnique();

        modelBuilder.Entity<MFinancialDocItemExpense>();

        modelBuilder.Entity<MDocumentNumberConfig>()
            .HasIndex(t => new { t.OrgId, t.DocumentType }).IsUnique();

        modelBuilder.Entity<IdentityUser>()
            .ToTable("AspNetUsers");

        modelBuilder.Entity<IdentityRole>()
            .ToTable("AspNetRoles");

        modelBuilder.Entity<MAuditTrack>();
        modelBuilder.Entity<MAuditNotice>();
        modelBuilder.Entity<MMerchantCurrency>();
        modelBuilder.Entity<MCurrencyAccount>();
        modelBuilder.Entity<MCurrencyAccountMerchant>();
        modelBuilder.Entity<MPortalPage>();
        modelBuilder.Entity<MPortalSession>();

        modelBuilder.Entity<MIoc>()
            .HasIndex(t => new { t.OrgId, t.IocType, t.IocValue }).IsUnique();

        modelBuilder.Entity<MInventoryDoc>()
            .HasIndex(t => new { t.OrgId, t.DocumentNo }).IsUnique();

        modelBuilder.Entity<MInventoryDocItem>()
            .Property(x => x.ItemQuantity)
            .HasPrecision(18, 6);

        modelBuilder.Entity<MInventoryDocItem>()
            .Property(x => x.ItemUnitPrice)
            .HasPrecision(18, 6);

        modelBuilder.Entity<MInventoryDocItem>()
            .Property(x => x.ItemAmount)
            .HasPrecision(18, 4);
    }
}
