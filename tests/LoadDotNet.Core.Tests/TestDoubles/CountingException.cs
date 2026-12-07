namespace LoadDotNet.Core.Tests.TestDoubles;

/// <summary>An exception that counts how often its message is read, which can cost a custom exception a lot.</summary>
internal sealed class CountingException : Exception
{
    private int _messageReads;

    public int MessageReads => Volatile.Read(ref _messageReads);

    public override string Message
    {
        get
        {
            Interlocked.Increment(ref _messageReads);
            return "costly message";
        }
    }
}
