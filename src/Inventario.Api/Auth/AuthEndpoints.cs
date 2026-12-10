using Inventario.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using System.Security.Claims;

namespace Inventario.Api.Auth
{
    public record RegisterRequest(string Username, string Email, string Password);
    public record LoginRequest(string Username, string Password);
    public record RefreshRequest(string RefreshToken);

    public record AuthResponse(string Token, DateTime ExpiresAtUtc, string RefreshToken);

    public static class AuthEndpoints
    {
        public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
        {
            var auth = app.MapGroup("/auth");

            auth.MapPost("/register", async (RegisterRequest request, AppDbContext db) =>
            {

                if (await db.Users.AnyAsync(u => u.Username == request.Username))
                {
                    return Results.Conflict(new { Message = "El nombre de usuario ya está en uso." });
                }

                var user = new User
                {
                    Username = request.Username,
                    Email = request.Email,
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password)
                };
                db.Users.Add(user);
                await db.SaveChangesAsync();

                return Results.Created($"/api/users/{user.Id}", new { user.Id, user.Username });
            });


            auth.MapPost("/login", async (LoginRequest request, AppDbContext db, TokenService tokenService, RefreshTokenService refreshTokenService) =>
            {
                var user = await db.Users.SingleOrDefaultAsync(u => u.Username == request.Username);
                if (user is null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
                {
                    return Results.Unauthorized();
                }
                var (token, expiresAtUtc) = tokenService.CreateAccessToken(user);
                var refresToken = await refreshTokenService.CreateAsync(user.Id);
                return Results.Ok(new AuthResponse(token, expiresAtUtc, refresToken));
            });


            app.MapGet("/me", (ClaimsPrincipal user) => Results.Ok(new
            {
                Id = user.FindFirstValue(JwtRegisteredClaimNames.Sub),
                Username = user.Identity?.Name,
                Role = user.FindFirstValue("role")
            }))
                .RequireAuthorization();

            app.MapGet("/admin/users", async (AppDbContext db) =>
            await db.Users.Select(u => new { u.Id, u.Username, u.Role }).ToListAsync())
                .RequireAuthorization(p => p.RequireRole("Admin"));


            //REFRESH
            auth.MapPost("/refresh", async (RefreshRequest request, RefreshTokenService refreshTokenService, TokenService tokenService) =>
            {
                if (string.IsNullOrWhiteSpace(request.RefreshToken))
                    return Results.Unauthorized();

                var result = await refreshTokenService.RotateAsync(request.RefreshToken);
                if (result is null)
                    return Results.Unauthorized();

                var (user, newRefreshToken) = result.Value;
                var (token, expiresAtUtc) = tokenService.CreateAccessToken(user);
                return Results.Ok(new AuthResponse(token, expiresAtUtc, newRefreshToken));
            });


            auth.MapPost("/logout", async (RefreshRequest request, RefreshTokenService refreshTokens) =>
            {
                if (!string.IsNullOrWhiteSpace(request.RefreshToken))
                    await refreshTokens.LogoutAsync(request.RefreshToken);

                return Results.NoContent();
            });

        }
    }
}
