namespace TidalSharp.Exceptions;

public class RateLimitedException : APIException
{
    public RateLimitedException() : base("Tidal rate limit reached.")
    {
    }
}
