using System;

namespace Fantasy.Exceptions
{
    public class MessageSchedulerException : Exception
    {
        public MessageSchedulerException() { }
    
        public MessageSchedulerException(string msg) : base(msg) { }
    }
}
