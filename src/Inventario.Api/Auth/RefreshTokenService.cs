using Inventario.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Security.Cryptography;
using System.Text;

namespace Inventario.Api.Auth
{
    public sealed class RefreshTokenService(AppDbContext db, IOptions<JwtOptions> options)
    {
        private readonly JwtOptions _opt = options.Value;

        public static string Hash(string token) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

        // Login: empieza una familia nueva (una sesión).
        public async Task<string> CreateAsync(int userId)
        {
            var token = Add(userId, Guid.NewGuid(), DateTime.UtcNow.AddDays(_opt.RefreshTokenDays));
            await db.SaveChangesAsync();
            return token;
        }

        // Refresh: gasta el token actual y entrega otro de la misma familia.
        public async Task<(User User, string NewToken)?> RotateAsync(string token)
        {
            var hash = Hash(token);
            var now = DateTime.UtcNow;

            var current = await db.RefreshTokens.AsNoTracking().Include(t => t.User)
                .SingleOrDefaultAsync(t => t.TokenHash == hash);
            if (current is null || current.ExpiredAtUtc <= now)
                return null;

            await using var tx = await db.Database.BeginTransactionAsync();

            // Solo una petición puede gastar el token: las demás obtienen 0 filas.
            var used = await db.RefreshTokens
                .Where(t => t.Id == current.Id && t.RevokedAtUtc == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, now));

            if (used == 0)
            {
                // Ya estaba gastado: posible robo. Se cierra toda la sesión.
                await RevokeFamilyAsync(current.FamilyId);
                await tx.CommitAsync();
                return null;
            }

            // Conserva la expiración original: renovar no alarga la sesión.
            var newToken = Add(current.UserId, current.FamilyId, current.ExpiredAtUtc);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return (current.User, newToken);
        }

        public async Task LogoutAsync(string token)
        {
            var hash = Hash(token);
            var current = await db.RefreshTokens.AsNoTracking()
                .SingleOrDefaultAsync(t => t.TokenHash == hash);
            if (current is not null)
                await RevokeFamilyAsync(current.FamilyId);
        }

        private Task<int> RevokeFamilyAsync(Guid familyId) =>
            db.RefreshTokens
                .Where(t => t.FamilyId == familyId && t.RevokedAtUtc == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, DateTime.UtcNow));

        private string Add(int userId, Guid familyId, DateTime expiresAtUtc)
        {
            var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
            db.RefreshTokens.Add(new RefreshToken
            {
                UserId = userId,
                FamilyId = familyId,
                TokenHash = Hash(token),
                CreateAtUtc = DateTime.UtcNow,
                ExpiredAtUtc = expiresAtUtc
            });
            return token;
        }
    }
}
