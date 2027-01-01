using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>Sign-in accounts.  Kept apart from the books so that backups never contain passwords.</summary>
public class AppDb(DbContextOptions<AppDb> options) : IdentityDbContext<IdentityUser>(options)
{
    public DbSet<EmailSettings> Email => Set<EmailSettings>();
    public DbSet<BackupCopySettings> BackupCopy => Set<BackupCopySettings>();
    public DbSet<UpdateCheck> Updates => Set<UpdateCheck>();
    public DbSet<BankLink> BankLink => Set<BankLink>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.Entity<EmailSettings>(e =>
        {
            e.Property(s => s.Id).ValueGeneratedNever();
            e.Property(s => s.Method).HasConversion<string>();
            e.ToTable(t => t.HasCheckConstraint("CK_Email_Single", "Id = 1"));
        });
        model.Entity<BackupCopySettings>(e =>
        {
            e.Property(s => s.Id).ValueGeneratedNever();
            e.ToTable(t => t.HasCheckConstraint("CK_BackupCopy_Single", "Id = 1"));
        });
        model.Entity<UpdateCheck>(e =>
        {
            e.Property(s => s.Id).ValueGeneratedNever();
            e.ToTable(t => t.HasCheckConstraint("CK_Updates_Single", "Id = 1"));
        });
        model.Entity<BankLink>(e =>
        {
            e.Property(s => s.Id).ValueGeneratedNever();
            e.ToTable(t => t.HasCheckConstraint("CK_BankLink_Single", "Id = 1"));
        });
    }
}

/// <summary>One company's books.</summary>
public class LedgerDb(DbContextOptions<LedgerDb> options) : DbContext(options)
{
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<BudgetAmount> Budgets => Set<BudgetAmount>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<PaymentTerm> Terms => Set<PaymentTerm>();
    public DbSet<Service> Services => Set<Service>();
    public DbSet<LedgerTransaction> Transactions => Set<LedgerTransaction>();
    public DbSet<SalesDocument> Sales => Set<SalesDocument>();
    public DbSet<CustomerPayment> Payments => Set<CustomerPayment>();
    public DbSet<Deposit> Deposits => Set<Deposit>();
    public DbSet<Vendor> Vendors => Set<Vendor>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<Transfer> Transfers => Set<Transfer>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<BankImport> BankImports => Set<BankImport>();
    public DbSet<BankLine> BankLines => Set<BankLine>();
    public DbSet<BankRule> BankRules => Set<BankRule>();
    public DbSet<BankLayout> BankLayouts => Set<BankLayout>();
    public DbSet<BankFeed> BankFeeds => Set<BankFeed>();
    public DbSet<BankLineCopy> BankLineCopies => Set<BankLineCopy>();
    public DbSet<EntryTemplate> EntryTemplates => Set<EntryTemplate>();
    public DbSet<StartingItem> StartingItems => Set<StartingItem>();
    public DbSet<HistoryImport> HistoryImports => Set<HistoryImport>();
    public DbSet<Receipt> Receipts => Set<Receipt>();
    public DbSet<MoveNote> MoveNotes => Set<MoveNote>();
    public DbSet<ImportedEntry> ImportedEntries => Set<ImportedEntry>();
    public DbSet<Reconciliation> Reconciliations => Set<Reconciliation>();
    public DbSet<ReconciledItem> ReconciledItems => Set<ReconciledItem>();
    public DbSet<CustomerRefund> Refunds => Set<CustomerRefund>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<OwnField> OwnFields => Set<OwnField>();
    public DbSet<TimeEntry> Time => Set<TimeEntry>();
    public DbSet<RunningTimer> Timers => Set<RunningTimer>();
    public DbSet<BillableCost> BillableCosts => Set<BillableCost>();
    public DbSet<Application> Applications => Set<Application>();
    public DbSet<JournalLine> Lines => Set<JournalLine>();
    public DbSet<AuditEntry> Audit => Set<AuditEntry>();
    public DbSet<Estimate> Estimates => Set<Estimate>();
    public DbSet<RecurringInvoice> Recurring => Set<RecurringInvoice>();
    public DbSet<RecurringRun> RecurringRuns => Set<RecurringRun>();
    public DbSet<SavedReport> SavedReports => Set<SavedReport>();
    public DbSet<ReportSet> ReportSets => Set<ReportSet>();
    public DbSet<Equipment> Equipment => Set<Equipment>();
    public DbSet<WriteOff> WriteOffs => Set<WriteOff>();
    public DbSet<Loan> Loans => Set<Loan>();
    public DbSet<LoanPayment> LoanPayments => Set<LoanPayment>();
    public DbSet<VendorBill> Bills => Set<VendorBill>();
    public DbSet<BillPayment> BillPayments => Set<BillPayment>();
    public DbSet<BillShare> BillShares => Set<BillShare>();
    public DbSet<PayRun> PayRuns => Set<PayRun>();
    public DbSet<RecurringExpense> RecurringExpenses => Set<RecurringExpense>();
    public DbSet<RecurringExpenseRun> RecurringExpenseRuns => Set<RecurringExpenseRun>();
    public DbSet<AccountantQuestion> AccountantQuestions => Set<AccountantQuestion>();
    public DbSet<CleanUpFine> CleanUpFine => Set<CleanUpFine>();
    public DbSet<EmailTemplate> EmailTemplates => Set<EmailTemplate>();
    public DbSet<ReminderStage> ReminderStages => Set<ReminderStage>();
    public DbSet<EmailRecord> Emails => Set<EmailRecord>();
    public DbSet<CompanySettings> Company => Set<CompanySettings>();

    /// <summary>Adds a line to History.  Saved along with whatever it describes.</summary>
    public void Note(string user, string action, string type, int id, string summary, string? reason = null) =>
        Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = user, Action = action, EntityType = type, EntityId = id, Summary = summary, OverrideReason = reason });

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<DateTime>().HaveConversion<UtcConverter>();
        // Money must be stored as whole cents.  This stops a decimal column from slipping in.
        builder.Properties<decimal>().HaveConversion<NoDecimals>();
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Account>(e =>
        {
            e.Property(a => a.Name).UseCollation("NOCASE");
            e.Property(a => a.Type).HasConversion<string>();
            e.Property(a => a.Role).HasConversion<string>();
            e.Property(a => a.TaxLine).HasConversion<string>();
            e.HasIndex(a => a.Name).IsUnique();
            e.HasIndex(a => a.Number).IsUnique().HasFilter("Number <> ''");
            e.HasIndex(a => a.Role).IsUnique().HasFilter("Role <> 'None'");
        });
        model.Entity<BudgetAmount>(e =>
        {
            e.HasIndex(b => new { b.AccountId, b.Month }).IsUnique();
            e.HasOne(b => b.Account).WithMany().HasForeignKey(b => b.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("CK_Budgets_AboveZero", "Cents > 0"));
        });
        model.Entity<Customer>(e =>
        {
            e.Property(c => c.Name).UseCollation("NOCASE");
            e.HasIndex(c => c.Name).IsUnique();
            e.Property(c => c.SendReminders).HasDefaultValue(true).HasSentinel(true);
            e.HasOne(c => c.Term).WithMany().HasForeignKey(c => c.TermId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<OwnField>(e =>
        {
            e.Property(f => f.On).HasConversion<string>();
            e.Property(f => f.Name).UseCollation("NOCASE");
            e.HasIndex(f => new { f.On, f.Name }).IsUnique();
        });
        model.Entity<Tag>(e =>
        {
            e.Property(t => t.Name).UseCollation("NOCASE");
            e.HasIndex(t => t.Name).IsUnique();
        });
        model.Entity<PaymentTerm>(e =>
        {
            e.Property(t => t.Name).UseCollation("NOCASE");
            e.HasIndex(t => t.Name).IsUnique();
            e.HasData(
                new PaymentTerm { Id = 1, Name = "Due on receipt", DueDays = 0 },
                new PaymentTerm { Id = 2, Name = "Net 15", DueDays = 15 },
                new PaymentTerm { Id = 3, Name = "Net 30", DueDays = 30 },
                new PaymentTerm { Id = 4, Name = "Net 45", DueDays = 45 },
                new PaymentTerm { Id = 5, Name = "Net 60", DueDays = 60 });
        });
        model.Entity<Service>(e =>
        {
            e.Property(s => s.Name).UseCollation("NOCASE");
            e.HasIndex(s => s.Name).IsUnique();
            e.HasOne(s => s.IncomeAccount).WithMany().HasForeignKey(s => s.IncomeAccountId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<LedgerTransaction>(e =>
        {
            e.Property(t => t.Type).HasConversion<string>();
            e.Property(t => t.Version).IsConcurrencyToken();
            e.HasIndex(t => t.Date);
            e.HasIndex(t => new { t.Type, t.Number }).IsUnique().HasFilter("Type IN ('Invoice', 'CreditMemo')");
            e.HasMany(t => t.Lines).WithOne(l => l.Transaction).HasForeignKey(l => l.TransactionId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<SalesDocument>(e =>
        {
            e.Property(s => s.Id).ValueGeneratedNever();
            e.HasOne(s => s.Transaction).WithOne().HasForeignKey<SalesDocument>(s => s.Id).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(s => s.Customer).WithMany().HasForeignKey(s => s.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(s => s.Estimate).WithMany().HasForeignKey(s => s.EstimateId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(s => s.ReceiptPayment).WithOne().HasForeignKey<SalesDocument>(s => s.ReceiptPaymentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(s => s.WritesOff).WithMany().HasForeignKey(s => s.WritesOffId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(s => s.Lines).WithOne().HasForeignKey(l => l.DocumentId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<SalesLine>(e =>
        {
            e.HasOne(l => l.Project).WithMany().HasForeignKey(l => l.ProjectId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(l => l.Tag).WithMany().HasForeignKey(l => l.TagId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(l => l.Service).WithMany().HasForeignKey(l => l.ServiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(l => l.Account).WithMany().HasForeignKey(l => l.AccountId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<CustomerPayment>(e =>
        {
            e.Property(p => p.Id).ValueGeneratedNever();
            e.Property(p => p.Method).HasConversion<string>();
            e.HasOne(p => p.Transaction).WithOne().HasForeignKey<CustomerPayment>(p => p.Id).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(p => p.Customer).WithMany().HasForeignKey(p => p.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(p => p.Account).WithMany().HasForeignKey(p => p.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(p => p.Deposit).WithMany(d => d.Payments).HasForeignKey(p => p.DepositId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("CK_Payments_Positive", "Cents > 0"));
        });
        model.Entity<Deposit>(e =>
        {
            e.Property(d => d.Id).ValueGeneratedNever();
            e.HasOne(d => d.Transaction).WithOne().HasForeignKey<Deposit>(d => d.Id).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(d => d.Account).WithMany().HasForeignKey(d => d.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(d => d.Other).WithOne().HasForeignKey(o => o.DepositId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<DepositLine>().HasOne(o => o.Account).WithMany().HasForeignKey(o => o.AccountId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Vendor>(e =>
        {
            e.Property(v => v.Name).UseCollation("NOCASE");
            e.HasIndex(v => v.Name).IsUnique();
            e.HasOne(v => v.Account).WithMany().HasForeignKey(v => v.AccountId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Expense>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasOne(x => x.Transaction).WithOne().HasForeignKey<Expense>(x => x.Id).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Vendor).WithMany().HasForeignKey(x => x.VendorId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.ExpenseId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<ExpenseLine>(e =>
        {
            e.HasOne(l => l.Account).WithMany().HasForeignKey(l => l.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(l => l.Project).WithMany().HasForeignKey(l => l.ProjectId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(l => l.Tag).WithMany().HasForeignKey(l => l.TagId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Transfer>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasOne(x => x.Transaction).WithOne().HasForeignKey<Transfer>(x => x.Id).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.From).WithMany().HasForeignKey(x => x.FromAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.To).WithMany().HasForeignKey(x => x.ToAccountId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<SavedReport>(e =>
        {
            e.Property(r => r.Name).UseCollation("NOCASE");
            e.HasIndex(r => r.Name).IsUnique();
            e.Property(r => r.Kind).HasConversion<string>();
            e.Property(r => r.Dates).HasConversion<string>();
            e.Property(r => r.Compare).HasConversion<string>();
            e.Property(r => r.Version).IsConcurrencyToken();
            e.HasOne<Account>().WithMany().HasForeignKey(r => r.AccountId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ReportSet>(e =>
        {
            e.Property(s => s.Name).UseCollation("NOCASE");
            e.HasIndex(s => s.Name).IsUnique();
        });
        model.Entity<Equipment>(e =>
        {
            e.Property(x => x.Version).IsConcurrencyToken();
            e.Ignore(x => x.IsGone).Ignore(x => x.WrittenOff).Ignore(x => x.Left);
            e.HasIndex(x => x.DisposalId).IsUnique();
            e.HasOne(x => x.Source).WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Disposal).WithMany().HasForeignKey(x => x.DisposalId).OnDelete(DeleteBehavior.Restrict);
            foreach (var account in new[] { nameof(SmartLedger.Data.Equipment.AssetAccountId), nameof(SmartLedger.Data.Equipment.WriteOffAccountId), nameof(SmartLedger.Data.Equipment.CostAccountId) })
                e.HasOne<Account>().WithMany().HasForeignKey(account).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<WriteOff>(e =>
        {
            e.HasKey(w => new { w.TransactionId, w.EquipmentId });
            e.HasOne(w => w.Transaction).WithMany().HasForeignKey(w => w.TransactionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(w => w.Equipment).WithMany(x => x.WriteOffs).HasForeignKey(w => w.EquipmentId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Loan>(e =>
        {
            e.Property(l => l.Version).IsConcurrencyToken();
            e.Property(l => l.Name).UseCollation("NOCASE");
            e.HasIndex(l => l.Name).IsUnique();
            e.HasIndex(l => l.AccountId).IsUnique();
            e.Ignore(l => l.Rate);
            e.HasOne(l => l.Account).WithMany().HasForeignKey(l => l.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(l => l.Vendor).WithMany().HasForeignKey(l => l.VendorId).OnDelete(DeleteBehavior.Restrict);
            foreach (var account in new[] { nameof(Loan.InterestAccountId), nameof(Loan.PaidFromAccountId) })
                e.HasOne<Account>().WithMany().HasForeignKey(account).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<LoanPayment>(e =>
        {
            e.HasKey(p => p.ExpenseId);
            e.HasOne(p => p.Expense).WithOne().HasForeignKey<LoanPayment>(p => p.ExpenseId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(p => p.Loan).WithMany().HasForeignKey(p => p.LoanId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<VendorBill>(e =>
        {
            e.ToTable("Bills");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasOne(x => x.Transaction).WithOne().HasForeignKey<VendorBill>(x => x.Id).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Vendor).WithMany().HasForeignKey(x => x.VendorId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.PayableId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.BillId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<VendorBillLine>(e =>
        {
            e.ToTable("BillLines");
            e.HasOne(l => l.Account).WithMany().HasForeignKey(l => l.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(l => l.Project).WithMany().HasForeignKey(l => l.ProjectId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(l => l.Tag).WithMany().HasForeignKey(l => l.TagId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<BillPayment>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasOne(x => x.Transaction).WithOne().HasForeignKey<BillPayment>(x => x.Id).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Vendor).WithMany().HasForeignKey(x => x.VendorId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<BillShare>(e =>
        {
            e.HasOne(x => x.Source).WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Bill).WithMany().HasForeignKey(x => x.BillId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<PayRun>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Ignore(x => x.Amounts);
            e.HasOne(x => x.Transaction).WithOne().HasForeignKey<PayRun>(x => x.Id).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.BankAccount).WithMany().HasForeignKey(x => x.BankAccountId).OnDelete(DeleteBehavior.Restrict);
            foreach (var account in new[] { nameof(PayRun.OfficerAccountId), nameof(PayRun.WagesAccountId), nameof(PayRun.TaxAccountId), nameof(PayRun.ContributionAccountId), nameof(PayRun.OwedAccountId) })
                e.HasOne<Account>().WithMany().HasForeignKey(account).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Attachment>().HasOne(a => a.Transaction).WithMany().HasForeignKey(a => a.TransactionId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<EntryTemplate>(e =>
        {
            e.HasIndex(t => t.Name).IsUnique();
            e.HasMany(t => t.Lines).WithOne().HasForeignKey(l => l.EntryTemplateId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<EntryTemplateLine>(e => e.HasOne(l => l.Account).WithMany().HasForeignKey(l => l.AccountId).OnDelete(DeleteBehavior.Restrict));
        model.Entity<StartingItem>(e =>
        {
            e.Property(i => i.Id).ValueGeneratedNever();
            e.HasOne(i => i.Transaction).WithOne().HasForeignKey<StartingItem>(i => i.Id).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(i => i.Account).WithMany().HasForeignKey(i => i.AccountId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<MoveNote>().HasKey(n => n.Key);
        model.Entity<ImportedEntry>(e =>
        {
            e.Property(i => i.Id).ValueGeneratedNever();
            // The database itself refuses the same transaction twice.
            e.HasIndex(i => i.Key).IsUnique();
            e.HasOne(i => i.Transaction).WithOne().HasForeignKey<ImportedEntry>(i => i.Id).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(i => i.Import).WithMany(i => i.Entries).HasForeignKey(i => i.HistoryImportId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Reconciliation>(e =>
        {
            e.HasOne(r => r.Account).WithMany().HasForeignKey(r => r.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(r => r.AccountId).IsUnique().HasFilter("CompletedAt IS NULL").HasDatabaseName("IX_Reconciliations_OneOpen");
            e.HasIndex(r => new { r.AccountId, r.StatementDate });
        });
        model.Entity<ReconciledItem>(e =>
        {
            // An entry can be ticked off only once per account, ever.
            e.HasKey(i => new { i.AccountId, i.TransactionId });
            e.HasOne(i => i.Reconciliation).WithMany(r => r.Items).HasForeignKey(i => i.ReconciliationId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(i => i.Account).WithMany().HasForeignKey(i => i.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(i => i.Transaction).WithMany().HasForeignKey(i => i.TransactionId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<BankImport>(e =>
        {
            e.HasOne(i => i.Account).WithMany().HasForeignKey(i => i.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<BankFeed>().WithMany().HasForeignKey(i => i.FeedId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<BankFeed>(e =>
        {
            e.HasIndex(f => f.Key).IsUnique();
            // Two connected accounts going to one of yours would mix their lines together.
            e.HasIndex(f => f.AccountId).IsUnique();
            e.HasOne(f => f.Account).WithMany().HasForeignKey(f => f.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("CK_BankFeeds_Start", "(AccountId IS NULL) = (StartFrom IS NULL)"));
        });
        model.Entity<BankLineCopy>(e =>
        {
            e.HasOne(c => c.Line).WithMany().HasForeignKey(c => c.LineId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<BankFeed>().WithMany().HasForeignKey(c => c.FeedId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<BankLine>(e =>
        {
            e.Property(l => l.Status).HasConversion<string>();
            e.HasOne(l => l.Import).WithMany().HasForeignKey(l => l.ImportId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(l => l.Account).WithMany().HasForeignKey(l => l.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(l => l.Transaction).WithMany().HasForeignKey(l => l.TransactionId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(l => new { l.AccountId, l.Status });
            // One bank line per entry per account.  A transfer has a line on each side.
            e.HasIndex(l => new { l.AccountId, l.TransactionId }).IsUnique().HasFilter("TransactionId IS NOT NULL");
            e.ToTable(t => t.HasCheckConstraint("CK_BankLines_Matched", "(Status = 'Matched') = (TransactionId IS NOT NULL)"));
        });
        model.Entity<BankRule>(e =>
        {
            e.HasOne(r => r.Vendor).WithMany().HasForeignKey(r => r.VendorId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(r => r.Account).WithMany().HasForeignKey(r => r.AccountId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<BankLayout>(e =>
        {
            e.HasKey(l => l.AccountId);
            e.HasOne(l => l.Account).WithMany().HasForeignKey(l => l.AccountId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Application>(e =>
        {
            e.HasOne(a => a.Source).WithMany().HasForeignKey(a => a.SourceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(a => a.Invoice).WithMany().HasForeignKey(a => a.InvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(a => a.Refund).WithMany().HasForeignKey(a => a.RefundId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => { t.HasCheckConstraint("CK_Applications_Positive", "Cents > 0"); t.HasCheckConstraint("CK_Applications_OneUse", "(InvoiceId IS NULL) <> (RefundId IS NULL)"); });
        });
        model.Entity<Project>(e =>
        {
            e.Property(p => p.Name).UseCollation("NOCASE");
            e.Property(p => p.Billing).HasConversion<string>();
            e.HasIndex(p => new { p.CustomerId, p.Name }).IsUnique();
            e.HasOne(p => p.Customer).WithMany().HasForeignKey(p => p.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<TimeEntry>(e =>
        {
            e.HasIndex(t => t.Date);
            e.HasOne(t => t.Project).WithMany().HasForeignKey(t => t.ProjectId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(t => t.Service).WithMany().HasForeignKey(t => t.ServiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(t => t.Invoice).WithMany().HasForeignKey(t => t.InvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => { t.HasCheckConstraint("CK_Time_Minutes", "Minutes > 0 AND BillMinutes >= Minutes"); t.HasCheckConstraint("CK_Time_Invoice", "(InvoiceId IS NULL) = (InvoiceLine IS NULL)"); });
        });
        model.Entity<BillableCost>(e =>
        {
            e.HasIndex(c => new { c.ExpenseId, c.LineNumber });
            e.HasIndex(c => new { c.VendorBillId, c.LineNumber });
            e.HasOne(c => c.Expense).WithMany().HasForeignKey(c => c.ExpenseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(c => c.VendorBill).WithMany().HasForeignKey(c => c.VendorBillId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(c => c.Customer).WithMany().HasForeignKey(c => c.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(c => c.Project).WithMany().HasForeignKey(c => c.ProjectId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(c => c.Invoice).WithMany().HasForeignKey(c => c.InvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => { t.HasCheckConstraint("CK_BillableCosts_Amounts", "CostCents > 0 AND BillCents >= CostCents"); t.HasCheckConstraint("CK_BillableCosts_Invoice", "(InvoiceId IS NULL) = (InvoiceLine IS NULL)"); t.HasCheckConstraint("CK_BillableCosts_Source", "(ExpenseId IS NULL) <> (VendorBillId IS NULL)"); });
        });
        model.Entity<RunningTimer>(e =>
        {
            e.Property(t => t.Id).ValueGeneratedNever();
            e.HasOne(t => t.Project).WithMany().HasForeignKey(t => t.ProjectId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(t => t.Service).WithMany().HasForeignKey(t => t.ServiceId).OnDelete(DeleteBehavior.SetNull);
            e.ToTable(t => t.HasCheckConstraint("CK_Timers_One", "Id = 1"));
        });
        model.Entity<CustomerRefund>(e =>
        {
            e.Property(r => r.Id).ValueGeneratedNever();
            e.Property(r => r.Method).HasConversion<string>();
            e.HasOne(r => r.Transaction).WithOne().HasForeignKey<CustomerRefund>(r => r.Id).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(r => r.Customer).WithMany().HasForeignKey(r => r.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(r => r.Account).WithMany().HasForeignKey(r => r.AccountId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<CompanySettings>().Property(c => c.SalesTaxName).HasDefaultValue("Sales tax");
        model.Entity<JournalLine>(e =>
        {
            e.HasOne(l => l.Account).WithMany().HasForeignKey(l => l.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("CK_Lines_NotZero", "Cents <> 0"));
        });
        model.Entity<AccountantQuestion>().HasIndex(q => new { q.YearEnd, q.Text }).IsUnique();
        model.Entity<CleanUpFine>(e =>
        {
            e.HasKey(f => new { f.Kind, f.RecordId });
            e.Property(f => f.Kind).HasConversion<string>();
        });
        model.Entity<EmailTemplate>(e =>
        {
            e.HasKey(t => t.Kind);
            e.Property(t => t.Kind).HasConversion<string>();
        });
        model.Entity<ReminderStage>(e =>
        {
            e.HasIndex(s => s.Days).IsUnique();
            e.HasData(SmartLedger.Core.EmailTemplates.Reminders.Select((r, i) => new ReminderStage { Id = i + 1, Days = r.Days, Subject = r.Text.Subject, Body = r.Text.Body }));
        });
        model.Entity<Estimate>(e =>
        {
            e.Property(x => x.Answer).HasConversion<string>();
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasIndex(x => x.Number).IsUnique();
            e.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            // Deleting an unused project hands the estimate back, so it can be billed here again.
            e.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.EstimateId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<RecurringInvoice>(e =>
        {
            e.Property(r => r.Name).UseCollation("NOCASE");
            e.Property(r => r.Every).HasConversion<string>();
            e.Property(r => r.Version).IsConcurrencyToken();
            e.HasIndex(r => r.Name).IsUnique();
            e.HasOne(r => r.Customer).WithMany().HasForeignKey(r => r.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(r => r.Lines).WithOne().HasForeignKey(l => l.RecurringInvoiceId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(r => r.Runs).WithOne(x => x.Recurring).HasForeignKey(x => x.RecurringInvoiceId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<RecurringLine>(e =>
        {
            e.HasOne(l => l.Service).WithMany().HasForeignKey(l => l.ServiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(l => l.Account).WithMany().HasForeignKey(l => l.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(l => l.Project).WithMany().HasForeignKey(l => l.ProjectId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(l => l.Tag).WithMany().HasForeignKey(l => l.TagId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<RecurringRun>(e =>
        {
            // The database itself refuses a second invoice for the same date.
            e.HasKey(x => new { x.RecurringInvoiceId, x.Date });
            e.HasIndex(x => x.InvoiceId).IsUnique();
            e.HasOne(x => x.Invoice).WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<RecurringExpense>(e =>
        {
            e.Property(r => r.Name).UseCollation("NOCASE");
            e.Property(r => r.Every).HasConversion<string>();
            e.Property(r => r.Version).IsConcurrencyToken();
            e.HasIndex(r => r.Name).IsUnique();
            e.Ignore(r => r.Cents);
            e.HasOne(r => r.Vendor).WithMany().HasForeignKey(r => r.VendorId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(r => r.Account).WithMany().HasForeignKey(r => r.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(r => r.Lines).WithOne().HasForeignKey(l => l.RecurringExpenseId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(r => r.Runs).WithOne(x => x.Recurring).HasForeignKey(x => x.RecurringExpenseId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<RecurringExpenseLine>(e =>
        {
            e.HasOne(l => l.Account).WithMany().HasForeignKey(l => l.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(l => l.Project).WithMany().HasForeignKey(l => l.ProjectId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(l => l.Tag).WithMany().HasForeignKey(l => l.TagId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<RecurringExpenseRun>(e =>
        {
            // The database itself refuses a second expense for the same date, or one expense for two dates.
            e.HasKey(x => new { x.RecurringExpenseId, x.Date });
            e.HasIndex(x => x.ExpenseId).IsUnique();
            e.HasOne(x => x.Expense).WithMany().HasForeignKey(x => x.ExpenseId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<EstimateLine>(e =>
        {
            e.HasOne(l => l.Service).WithMany().HasForeignKey(l => l.ServiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(l => l.Account).WithMany().HasForeignKey(l => l.AccountId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<EmailRecord>(e =>
        {
            e.HasOne(r => r.Estimate).WithMany().HasForeignKey(r => r.EstimateId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(r => r.Customer).WithMany().HasForeignKey(r => r.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("CK_Emails_OneSubject", "(TransactionId IS NOT NULL) + (EstimateId IS NOT NULL) + (CustomerId IS NOT NULL) + (YearEnd IS NOT NULL) + (ReportSet IS NOT NULL) = 1"));
            e.Property(r => r.Status).HasConversion<string>();
            e.HasOne(r => r.Transaction).WithMany().HasForeignKey(r => r.TransactionId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<AuditEntry>().HasIndex(a => new { a.EntityType, a.EntityId });
        model.Entity<CompanySettings>(e =>
        {
            e.Property(c => c.Id).ValueGeneratedNever();
            e.Property(c => c.Kind).HasConversion<string>().HasDefaultValue(BusinessKind.SCorporation).HasSentinel(BusinessKind.SCorporation);
            e.Property(c => c.LookLayout).HasConversion<string>().HasDefaultValue(DocumentLayout.Classic).HasSentinel(DocumentLayout.Classic);
            e.Property(c => c.ShowQuantity).HasDefaultValue(true).HasSentinel(true);
            e.Property(c => c.ShowRate).HasDefaultValue(true).HasSentinel(true);
            e.Property(c => c.QuantityName).HasDefaultValue("Quantity");
            e.ToTable(t => t.HasCheckConstraint("CK_Company_Single", "Id = 1"));
        });
    }

    private class UtcConverter() : ValueConverter<DateTime, DateTime>(
        v => v.ToUniversalTime(), v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    private class NoDecimals() : ValueConverter<decimal, long>(v => Fail(), v => Fail())
    {
        private static long Fail() => throw new NotSupportedException("Store money as cents, not decimal.");
    }
}

// Used only by the "dotnet ef" command when creating migrations.
internal class AppDbDesign : IDesignTimeDbContextFactory<AppDb>
{
    public AppDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<AppDb>().UseSqlite("Data Source=:memory:").Options);
}

internal class LedgerDbDesign : IDesignTimeDbContextFactory<LedgerDb>
{
    public LedgerDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<LedgerDb>().UseSqlite("Data Source=:memory:").Options);
}
