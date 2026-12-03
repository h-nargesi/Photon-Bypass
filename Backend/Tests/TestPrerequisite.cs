namespace PhotonBypass.Test;

/// <summary>
/// The trait that declares what a test class needs from its host:
/// <c>[Trait(TestPrerequisite.Key, TestPrerequisite.Vm)]</c>. A class without
/// it needs nothing; the heaviest prerequisite of a run is what the filter
/// selects on: <c>dotnet test --filter 'Prerequisite!=Vm'</c>.
/// </summary>
public static class TestPrerequisite
{
    public const string Key = "Prerequisite";

    /// <summary>The local SQL Server: the class builds real catalogs.</summary>
    public const string Mssql = "Mssql";

    /// <summary>
    /// The local VirtualBox test VMs with their provisioned keys; for a class on
    /// the scenario host, the SQL Server as well.
    /// </summary>
    public const string Vm = "Vm";
}
