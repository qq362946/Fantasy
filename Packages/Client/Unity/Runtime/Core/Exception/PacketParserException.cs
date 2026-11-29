using System;

namespace Fantasy.Exceptions
{
    public sealed class PacketParserException : Exception
    {
        public PacketParserException() { }
    
        public PacketParserException(string msg) : base(msg) { }
    }
}
