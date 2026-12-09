namespace Elcano.Core;

public static class PreviewReadPolicy
{
    public const int InitialColumns = 12;
    public const int MaxColumns = 64;
    public const int HttpTimeoutSeconds = 120;
    public static TimeSpan OperationTimeout => TimeSpan.FromMinutes(5);
}
