namespace Acme.Cross;

// The override drops the inherited Overridable entry: the run name could mean either method.
public class DerivedTwo : AbstractBase
{
    public override void Overridable() { }
}
