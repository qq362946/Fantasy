using System.Threading.Tasks;

namespace Fantasy.Assembly
{
    public interface IAssemblyInitializer
    {
        string AssemblyName { get; }
        long AssemblyManifestId { get; }
        System.Reflection.Assembly Assembly { get; }
    
        Task Initialize();
    
        void Register(ISourceGenerator sourceGenerator);
    
        ISourceGenerator[] GetSourceGenerators();
    }
}
