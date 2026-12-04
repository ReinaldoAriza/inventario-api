namespace Inventario.Api.Data
{
    public class RefreshToken
    {
        public int Id { get; set; }
        public int UserId { get; set; }
        public string TokenHash { get; set; }
        public Guid FamilyId { get; set; }
        public DateTime CreateAtUtc { get; set; }
        public DateTime ExpiredAtUtc { get; set; }
        public DateTime? RevokedAtUtc { get; set; }

        public User User { get; set; } = null!;
    }
}
