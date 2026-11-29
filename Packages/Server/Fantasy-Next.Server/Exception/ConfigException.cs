namespace Fantasy.Exceptions;

public sealed class NotFoundProcessConfigException : Exception
{
    public NotFoundProcessConfigException() { }
    
    public NotFoundProcessConfigException(string msg) : base(msg) { }
}

public sealed class NotFoundMachineConfigException : Exception
{
    public NotFoundMachineConfigException() { }
    
    public NotFoundMachineConfigException(string msg) : base(msg) { }
}