namespace LoadDotNet.Core.Tests.TestDoubles;

/// <summary>An exception whose message is null, against the contract of <see cref="Exception.Message"/>, as old or careless code can make one.</summary>
internal sealed class MessagelessException : Exception
{
    public override string Message => null!;
}
