using CapyData.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;

namespace CapyData;

public class CapyDbContext : IdentityDbContext<Capybara, HerdRole, int>
{
    public CapyDbContext(DbContextOptions options) : base(options)
    {
    }

    public DbSet<Supporter> Supporters => Set<Supporter>();
    public DbSet<Tag> Tags => Set<Tag>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Supporter>(entity =>
        {
            entity.ToTable("Supporters");
            entity.Property(s => s.Name).HasMaxLength(100).IsRequired();
            entity.Property(s => s.Email).HasMaxLength(256);
            entity.Property(s => s.Phone).HasMaxLength(50);
            entity.Property(s => s.DeltaChat).HasMaxLength(500);
            entity.Property(s => s.OtherOffer).HasMaxLength(2000);
            entity.Property(s => s.Address).HasMaxLength(500);
            entity.Property(s => s.ResolvedAddress).HasMaxLength(1000);
            entity.Property(s => s.OsmType).HasMaxLength(20);
            entity.HasIndex(s => s.CreatedAt);
            entity.HasIndex(s => s.PlannedVisitOn);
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

        builder.Entity<Tag>(entity =>
        {
            entity.ToTable("Tags");
            entity.Property(t => t.Name).HasMaxLength(100).IsRequired();
            entity.Property(t => t.Code).HasMaxLength(20);
            entity.HasIndex(t => t.Name).IsUnique();
            entity.HasIndex(t => t.Code).IsUnique();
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
