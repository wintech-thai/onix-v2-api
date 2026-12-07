using Microsoft.EntityFrameworkCore;
using Its.Onix.Api.Models;

namespace Its.Onix.Api.Database
{
    public interface IDataContext : IDisposable
    {
        int SaveChanges();
        Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry Entry(object entity);
        public DbSet<MOrganization>? Organizations { get; set; }
        public DbSet<MApiKey>? ApiKeys { get; set; }
        public DbSet<MPaymentGateway>? PaymentGateways { get; set; }
        public DbSet<MRole>? Roles { get; set; }
        public DbSet<MUser>? Users { get; set; }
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
    }
}