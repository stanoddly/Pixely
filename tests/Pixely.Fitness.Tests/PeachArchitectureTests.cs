using Pixely.Fitness;

namespace Pixely.Fitness.Tests;

// The Peachy fixture is the smallest game the rules resolve: a Game with one state root, a Frontend and an Executable.
// Its Game and its Frontend both reference the library Tumble, and its state root holds a Tumble type.
public sealed class PeachArchitectureTests
{
    [Test]
    public void EvaluateResolvesTheGameWithoutRecursing()
    {
        FitnessReport report = PeachArchitecture.Evaluate(new PeachArchitectureOptions("Peachy"));

        Assert.That(report["GameResolvesFromPrefix"].IsFit, Is.True, report.ToString());
    }

    [Test]
    public void FrameworkValueTypesCountAsPrimitives()
    {
        FitnessReport report = PeachArchitecture.Evaluate(new PeachArchitectureOptions("Peachy"));

        Assert.That(report["StateGraphStaysInState"].Violations, Has.None.StartsWith("System.").And.None.StartsWith("Pixely."));
        Assert.That(report["StateReadsReturnNoTransportRecords"].IsFit, Is.True, report.ToString());
    }

    [Test]
    public void GameReferencingAnUnlistedLibraryIsAViolation()
    {
        Assert.That(AssemblyReferenceViolations(), Has.One.EqualTo("Peachy.Game -> Tumble"));
    }

    [Test]
    public void ListedLibraryIsAllowedInGameOnly()
    {
        IReadOnlyList<string> violations = AssemblyReferenceViolations(new ExtraReference("Tumble", "the rules need rigid bodies"));

        Assert.That(violations, Is.EqualTo(new[] { "Peachy.Frontend -> Tumble" }));
    }

    [Test]
    public void LibraryListedInAnotherCasingIsNotAllowed()
    {
        IReadOnlyList<string> violations = AssemblyReferenceViolations(new ExtraReference("tumble", "the rules need rigid bodies"));

        Assert.That(violations, Has.One.EqualTo("Peachy.Game -> Tumble"));
    }

    [Test]
    public void ListedLibraryWithoutAJustificationIsAViolation()
    {
        IReadOnlyList<string> violations = AssemblyReferenceViolations(new ExtraReference("Tumble", " "));

        Assert.That(violations, Has.One.EqualTo("Tumble: listed in ExtraGameReferences without a justification"));
    }

    [Test]
    public void ListedLibraryThatGameDoesNotReferenceIsAViolation()
    {
        IReadOnlyList<string> violations = AssemblyReferenceViolations(new ExtraReference("Tumble", "the rules need rigid bodies"), new ExtraReference("Wayfinder", "the rules need navigation meshes"));

        Assert.That(violations, Has.One.EqualTo("Wayfinder: listed in ExtraGameReferences but Peachy.Game does not reference it"));
    }

    [Test]
    public void ListedLibraryTypeInStateIsAViolation()
    {
        FitnessReport report = PeachArchitecture.Evaluate(new PeachArchitectureOptions("Peachy") { ExtraGameReferences = [new ExtraReference("Tumble", "the rules need rigid bodies")] });

        Assert.That(report["StateGraphStaysInState"].Violations, Is.EqualTo(new[] { "Tumble.Simulation" }));
    }

    private static IReadOnlyList<string> AssemblyReferenceViolations(params ExtraReference[] listed)
    {
        return PeachArchitecture.Evaluate(new PeachArchitectureOptions("Peachy") { ExtraGameReferences = listed })["AssemblyReferencesMatchTheGraph"].Violations;
    }
}
