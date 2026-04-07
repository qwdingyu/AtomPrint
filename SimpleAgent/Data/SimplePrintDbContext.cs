using Microsoft.EntityFrameworkCore;
using ZL.Print.WebAgent.Data;

namespace ZL.Print.WebAgent.Simple.Data
{
    /// <summary>
    /// Standard edition schema: keep only baseline tables required by simple print APIs.
    /// </summary>
    public class SimplePrintDbContext : PrintDbContext
    {
        public SimplePrintDbContext(DbContextOptions<SimplePrintDbContext> options) : base(options)
        {
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Ignore<LabelCounter>();
            modelBuilder.Ignore<PrintWebhook>();
            modelBuilder.Ignore<PrinterEventLog>();
            modelBuilder.Ignore<ModbusPointMapping>();
            modelBuilder.Ignore<IoTriggerConfig>();
            modelBuilder.Ignore<PrintDispatchJob>();

            modelBuilder.Entity<PrinterConfig>().HasIndex(p => p.Name).IsUnique();
            modelBuilder.Entity<PrinterConfig>().HasIndex(p => p.GroupName);
            modelBuilder.Entity<LabelTemplate>().HasIndex(p => p.Name).IsUnique();
            modelBuilder.Entity<PrintJobLog>().HasIndex(p => p.StartTime);
            modelBuilder.Entity<SystemUser>().HasIndex(u => u.Username).IsUnique();
            modelBuilder.Entity<SystemParameter>().HasKey(s => s.Key);
        }
    }
}
