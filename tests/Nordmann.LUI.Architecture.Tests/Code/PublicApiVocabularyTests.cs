using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using NetArchTest.Rules;
using Nordmann.LUI.Testing;
using Shouldly;
using static Nordmann.LUI.Architecture.Tests.Code.PublicApiSurface;
using TestResult = NetArchTest.Rules.TestResult;

namespace Nordmann.LUI.Architecture.Tests.Code;

/// <summary>
/// The words of the public API (ADR-0014): the content sources are called <c>Embedded</c> and <c>Linked</c>, the
/// retired word is on no name a consumer can see — and the guard that reads the names reads the public surface and only that.
/// </summary>
public sealed class PublicApiVocabularyTests
{
    [Fact]
    public void The_content_sources_are_called_Embedded_and_Linked_and_the_old_word_is_gone_from_the_public_surface()
    {
        // In .NET "owned" is the vocabulary of lifetime (Autofac's Owned<T>, an owned IDisposable); the index of LUI's own
        // table is a singleton that is never disposed. The content source is called Embedded (ADR-0023, issue #41).
        var types = PackageAssemblies.SelectMany(assembly => assembly.GetExportedTypes()).ToArray();

        var offenders = types
            .SelectMany(SurfaceNames)
            .Where(name => name.Contains("Owned", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        offenders.ShouldBeEmpty("No public type, member or parameter says 'Owned' — the content source is 'Embedded'.");
        types.ShouldContain(type => string.Equals(type.Name, "LuiEmbeddedIndex`1", StringComparison.Ordinal), "the guard sees the renamed type");
    }

    [Fact]
    public void The_guard_of_the_vocabulary_reads_the_public_surface_and_only_that()
    {
        // Review of pull request 46: the first version missed the parameters of a public constructor and tripped over a
        // private property. A guard that reads the wrong surface is worse than none — it feigns a promise.
        var names = new[] { typeof(PublicSurfaceProbe), typeof(PrivateSurfaceProbe) }.SelectMany(SurfaceNames).ToArray();

        // public: the type, a constructor parameter, a method and its parameter, a property, a protected member, a field
        names.ShouldContain(name => name.EndsWith("PublicSurfaceProbe..ctor(owned)", StringComparison.Ordinal), "a public constructor parameter");
        names.ShouldContain(name => name.EndsWith("PublicSurfaceProbe.Ask(owned)", StringComparison.Ordinal), "a public method parameter");
        names.ShouldContain(name => name.EndsWith("PublicSurfaceProbe.OwnedProperty", StringComparison.Ordinal), "a public property");
        names.ShouldContain(name => name.EndsWith("PublicSurfaceProbe.OwnedProtected", StringComparison.Ordinal), "a protected property of an open class");
        names.ShouldContain(name => name.EndsWith("PublicSurfaceProbe.OwnedField", StringComparison.Ordinal), "a public field");

        // not public: nothing of the private members, however they are named
        names.ShouldNotContain(name => name.Contains("OwnedCache", StringComparison.Ordinal), "a private property");
        names.ShouldNotContain(name => name.Contains("OwnedSecret", StringComparison.Ordinal), "a private method");
        names.ShouldNotContain(name => name.Contains("hidden", StringComparison.Ordinal), "the parameter of a private constructor");
        names.ShouldNotContain(name => name.Contains("OwnedInternal", StringComparison.Ordinal), "an internal member");
    }

#pragma warning disable CA1051, CA1822, CA1823, CA1812, CS0169, CS0414, IDE0051, IDE0052, IDE0060, S1144, S4487, S1450
    /// <summary>A type with a retired word in every place a consumer can see — for the guard of the guard.</summary>
    public class PublicSurfaceProbe
    {
        public int OwnedField;

        public PublicSurfaceProbe(string owned)
        {
        }

        public string OwnedProperty { get; set; } = string.Empty;

        protected string OwnedProtected { get; set; } = string.Empty;

        internal string OwnedInternal { get; set; } = string.Empty;

        public void Ask(string owned)
        {
        }
    }

    /// <summary>A type whose retired words are all out of sight.</summary>
    public sealed class PrivateSurfaceProbe
    {
        private PrivateSurfaceProbe(int hidden)
        {
        }

        private string OwnedCache { get; set; } = string.Empty;

        private void OwnedSecret(string hidden)
        {
        }
    }
#pragma warning restore CA1051, CA1822, CA1823, CA1812, CS0169, CS0414, IDE0051, IDE0052, IDE0060, S1144, S4487, S1450
}
