using Acme.Shared;

namespace Acme.Cross.Usings
{
    public class ByUsing : SharedBase
    {
    }

    // No `using Acme.Global` here: the global using in GlobalUsings.cs brings GlobalBase in.
    public class ByGlobalUsing : GlobalBase
    {
    }
}
