namespace Fantasy.Exceptions;

public sealed class MessageSchedulerException : Exception
{
    public MessageSchedulerException() { }
    
    public MessageSchedulerException(string msg) : base(msg) { }
}