using CapyData.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Linq;

namespace CapyData;

public class CapyDbContext : IdentityDbContext<Capybara, HerdRole, int>
{
    public CapyDbContext(DbContextOptions options) : base(options)
    {
    }

    public DbSet<Supporter> Supporters => Set<Supporter>();
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<TagKind> TagKinds => Set<TagKind>();
    public DbSet<Region> Regions => Set<Region>();
    public DbSet<EmailTemplate> EmailTemplates => Set<EmailTemplate>();
    public DbSet<Visit> Visits => Set<Visit>();
    public DbSet<Email> Emails => Set<Email>();
    public DbSet<EmailRecipient> EmailRecipients => Set<EmailRecipient>();
    public DbSet<EmailAttachment> EmailAttachments => Set<EmailAttachment>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Supporter>(entity =>
        {
            entity.ToTable("Supporters");
            entity.Property(s => s.Name).HasMaxLength(100).IsRequired();
            entity.Property(s => s.Email).HasMaxLength(256);
            entity.Property(s => s.Phone).HasMaxLength(50);
            entity.Property(s => s.Url).HasMaxLength(500);
            entity.Property(s => s.OtherOffer).HasMaxLength(2000);
            entity.Property(s => s.Address).HasMaxLength(500);
            entity.Property(s => s.OsmType).HasMaxLength(20);
            entity.HasIndex(s => s.CreatedAt);
            entity.HasOne(s => s.Region)
                .WithMany(r => r.Supporters)
                .HasForeignKey(s => s.RegionId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(s => s.Tags)
                .WithMany(t => t.Supporters)
                .UsingEntity<Dictionary<string, object>>(
                    "SupporterTags",
                    right => right.HasOne<Tag>().WithMany().HasForeignKey("TagId").OnDelete(DeleteBehavior.Cascade),
                    left => left.HasOne<Supporter>().WithMany().HasForeignKey("SupporterId").OnDelete(DeleteBehavior.Cascade),
                    join =>
                    {
                        join.ToTable("SupporterTags");
                        join.HasKey("SupporterId", "TagId");
                        join.HasIndex("TagId");
                    });
        });

        builder.Entity<Visit>(entity =>
        {
            entity.ToTable("Visits");
            // Al più una visita per giorno per ciascun supporter.
            entity.HasIndex(v => new { v.SupporterId, v.Date }).IsUnique();
            entity.HasIndex(v => v.Date);
            entity.HasIndex(v => new { v.IsPublicEvent, v.Date });
            entity.Property(v => v.Title).HasMaxLength(200);
            entity.Property(v => v.Description).HasMaxLength(2000);
            entity.Property(v => v.Url).HasMaxLength(500);
            entity.HasOne(v => v.Supporter)
                .WithMany(s => s.PlannedVisits)
                .HasForeignKey(v => v.SupporterId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Region>(entity =>
        {
            entity.ToTable("Regions");
            entity.Property(r => r.Id).ValueGeneratedNever();
            entity.Property(r => r.Code).HasMaxLength(10);
            entity.Property(r => r.Name).HasMaxLength(100);
            entity.HasIndex(r => r.Code).IsUnique();
            entity.HasIndex(r => r.Name).IsUnique();
            entity.HasData(ItalianRegions.All.Select(r => new Region { Id = r.Id, Code = r.Code, Name = r.Name }));
        });

        builder.Entity<Tag>(entity =>
        {
            entity.ToTable("Tags");
            entity.Property(t => t.Name).HasMaxLength(100).IsRequired();
            entity.HasIndex(t => new { t.TagKindId, t.Name }).IsUnique();
            entity.HasOne(t => t.TagKind)
                .WithMany(k => k.Tags)
                .HasForeignKey(t => t.TagKindId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<TagKind>(entity =>
        {
            entity.ToTable("TagKinds");
            entity.Property(k => k.Description).HasMaxLength(100).IsRequired();
            entity.HasIndex(k => k.Description).IsUnique();
            entity.HasIndex(k => k.Order);
        });

        builder.Entity<EmailTemplate>(entity =>
        {
            entity.ToTable("EmailTemplates");
            entity.Property(t => t.Description).HasMaxLength(200).IsRequired();
            entity.Property(t => t.Subject).HasMaxLength(500).IsRequired();
            entity.Property(t => t.Body).IsRequired();
            entity.HasIndex(t => t.Description).IsUnique();
        });

        builder.Entity<Email>(entity =>
        {
            entity.ToTable("Emails");
            // 500 caratteri: un indice SQL Server su nvarchar(998) supererebbe i 1700 byte ammessi per la chiave.
            entity.Property(e => e.MessageId).HasMaxLength(500);
            entity.Property(e => e.InReplyTo).HasMaxLength(500);
            entity.Property(e => e.FromAddress).HasMaxLength(320).IsRequired();
            entity.Property(e => e.FromName).HasMaxLength(256);
            entity.Property(e => e.Subject).HasMaxLength(998).IsRequired();
            entity.HasIndex(e => e.MessageId);
            entity.HasIndex(e => e.Date);
            entity.HasIndex(e => new { e.Direction, e.Date });
            entity.HasIndex(e => new { e.SupporterId, e.Date });
            // Relazione facoltativa: eliminando il supporter l'email resta in archivio, senza associazione.
            entity.HasOne(e => e.Supporter)
                .WithMany(s => s.Emails)
                .HasForeignKey(e => e.SupporterId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<EmailRecipient>(entity =>
        {
            entity.ToTable("EmailRecipients");
            entity.Property(r => r.Address).HasMaxLength(320).IsRequired();
            entity.Property(r => r.Name).HasMaxLength(256);
            entity.HasIndex(r => r.Address);
            entity.HasOne(r => r.Email)
                .WithMany(e => e.Recipients)
                .HasForeignKey(r => r.EmailId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<EmailAttachment>(entity =>
        {
            entity.ToTable("EmailAttachments");
            entity.Property(a => a.FileName).HasMaxLength(255).IsRequired();
            entity.Property(a => a.ContentType).HasMaxLength(255);
            entity.Property(a => a.ContentId).HasMaxLength(500);
            entity.Property(a => a.Content).IsRequired();
            entity.HasOne(a => a.Email)
                .WithMany(e => e.Attachments)
                .HasForeignKey(a => a.EmailId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Capybara>(entity =>
        {
            entity.ToTable("Capybaras");
            entity.Property(c => c.Nickname).HasMaxLength(50);
            // 45 caratteri bastano per la forma testuale più lunga di un IPv6 (con IPv4 incorporato).
            entity.Property(c => c.RegisteredFromIp).HasMaxLength(45);
        });
        builder.Entity<HerdRole>().ToTable("HerdRoles");
        builder.Entity<IdentityUserRole<int>>().ToTable("CapybaraHerdRoles");
        builder.Entity<IdentityUserClaim<int>>().ToTable("CapybaraClaims");
        builder.Entity<IdentityUserLogin<int>>().ToTable("CapybaraLogins");
        builder.Entity<IdentityUserToken<int>>().ToTable("CapybaraTokens");
        builder.Entity<IdentityRoleClaim<int>>().ToTable("HerdRoleClaims");
    }
}
