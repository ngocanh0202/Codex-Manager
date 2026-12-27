using System.Security.Cryptography;
using System.Text;

namespace Cxm.Web;

/// <summary>Only a browser opened from this app may use the page: a short-lived code is exchanged once for a session cookie.</summary>
internal sealed class OneTimeAccess(Func<DateTimeOffset> now)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);
    private readonly Lock _gate = new();
    private readonly Dictionary<string, DateTimeOffset> _codes = [];

    public string Session { get; } = NewSecret();

    public string CreateCode()
    {
        lock (_gate)
        {
            foreach (var expired in _codes.Where(code => code.Value < now()).Select(code => code.Key).ToList()) _codes.Remove(expired);
            var created = NewSecret();
            _codes[created] = now() + Lifetime;
            return created;
        }
    }

    public bool Redeem(string? code)
    {
        lock (_gate) return code is not null && _codes.Remove(code, out var expires) && now() <= expires;
    }

    public bool IsSession(string? value) =>
        value is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(value), Encoding.UTF8.GetBytes(Session));

    private static string NewSecret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
}
