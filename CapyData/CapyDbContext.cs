using CapyData.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace CapyData;

public class CapyDbContext : IdentityDbContext<Capybara, HerdRole, int>
{
    public CapyDbContext(DbContextOptions options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Capybara>(entity =>
        {
            entity.ToTable("Capybaras");
            entity.Property(c => c.Nickname).HasMaxLength(50);
        });
        builder.Entity<HerdRole>().ToTable("HerdRoles");
        builder.Entity<IdentityUserRole<int>>().ToTable("CapybaraHerdRoles");
        builder.Entity<IdentityUserClaim<int>>().ToTable("CapybaraClaims");
        builder.Entity<IdentityUserLogin<int>>().ToTable("CapybaraLogins");
        builder.Entity<IdentityUserToken<int>>().ToTable("CapybaraTokens");
        builder.Entity<IdentityRoleClaim<int>>().ToTable("HerdRoleClaims");
    }
}
