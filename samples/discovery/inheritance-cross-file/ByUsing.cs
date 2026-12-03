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

    // Derives from the global alias's Acme.Packaged.LegacyBase, not Acme.Legacy.LegacyBase:
    // not followed, so no entry for Old.
    public class ByGlobalAlias : LegacyBase
    {
    }
}
