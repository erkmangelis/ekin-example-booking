using System.Security.Cryptography;
using System.Text;

namespace Booking.Api.Features.Bookings;

/// <summary>The secret in a customer's manage link. Only its hash is stored, so a database leak cannot cancel bookings.</summary>
internal static class ManageToken
{
    public static string New() => Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>A token this app could have issued: 43 base64url characters. Anything else is not looked up.</summary>
    public static bool LooksValid(string token) =>
        token.Length == 43 && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>Short booking codes without look-alike characters (no 0/O, 1/I/L).</summary>
internal static class BookingReference
{
    public const int Length = 6;
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    public static string New() => RandomNumberGenerator.GetString(Alphabet, Length);
}
