using Frost.Core.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Frost.Core.Data;

/// <summary>
/// Identity の表の名前を、AspNetUsers などから短い名前に変える。
/// Identity は表の名前を Fluent API で決めていて、属性より優先されるため、ここでも Fluent API で上書きする。
/// </summary>
public static class IdentityTables
{
    public static void Configure(ModelBuilder b)
    {
        b.Entity<User>().ToTable("users");
        b.Entity<IdentityRole<Guid>>().ToTable("roles");
        b.Entity<IdentityUserRole<Guid>>().ToTable("user_roles");
        b.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims");
        b.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins");
        b.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens");
        b.Entity<IdentityRoleClaim<Guid>>().ToTable("role_claims");
    }
}
