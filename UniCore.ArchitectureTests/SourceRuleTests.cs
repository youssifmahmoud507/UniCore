using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Reflection;

namespace UniCore.ArchitectureTests
{
    /// <summary>
    /// Source-level layer rules (Week 25). They complement <see cref="LayerDependencyTests"/>, which only
    /// sees assembly references: these catch a forbidden namespace even when the package is already
    /// referenced transitively.
    /// </summary>
    public class SourceRuleTests
    {
        private static readonly string[] DomainForbidden =
        [
            "UniCore.Application", "UniCore.Infrastructure", "UniCore.Api",
            "Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore",
            "Microsoft.Extensions.Identity", "Microsoft.Extensions.DependencyInjection",
            "Microsoft.Extensions.Logging", "Microsoft.Extensions.Hosting",
            "Hangfire", "System.Data"
        ];

        private static readonly string[] ApplicationForbidden =
        [
            "UniCore.Infrastructure", "UniCore.Api",
            "Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore",
            "Hangfire", "System.Data"
        ];

        private static List<string> Forbidden(string project, string[] prefixes, Func<SourceScanner.SourceFile, bool>? skip = null)
        {
            var violations = new List<string>();

            foreach (var file in SourceScanner.Files(project))
            {
                if (skip is not null && skip(file)) continue;

                foreach (var (name, line) in SourceScanner.ReferencedNamespaces(file))
                {
                    var hit = prefixes.FirstOrDefault(p => SourceScanner.StartsWithNamespace(name, p));
                    if (hit is not null)
                        violations.Add($"{file.RelativePath}:{line}  {name}");
                }
            }

            return violations;
        }

        [Fact]
        public void Domain_source_does_not_use_frameworks_or_outer_layers()
        {
            var v = Forbidden("UniCore.Domain", DomainForbidden);

            Assert.True(v.Count == 0, "Domain must stay framework-free (no EF / Identity / ASP.NET / DI / outer layers):\n" + string.Join("\n", v));
        }

        [Fact]
        public void Application_source_does_not_use_infrastructure_or_web_frameworks()
        {
            var v = Forbidden("UniCore.Application", ApplicationForbidden);

            Assert.True(v.Count == 0, "Application must depend on abstractions only:\n" + string.Join("\n", v));
        }

        [Fact]
        public void Api_uses_Infrastructure_and_EF_only_from_Program_composition_root()
        {
            var v = Forbidden("UniCore.Api",
                ["UniCore.Infrastructure", "Microsoft.EntityFrameworkCore"],
                skip: f => f.RelativePath == "UniCore.Api/Program.cs");

            Assert.True(v.Count == 0, "Only Program.cs (composition root) may touch Infrastructure/EF:\n" + string.Join("\n", v));
        }

        [Theory]
        [InlineData("UniCore.Domain")]
        [InlineData("UniCore.Application")]
        public void Domain_and_Application_read_time_only_through_IClock(string project)
        {
            var v = new List<string>();

            foreach (var file in SourceScanner.Files(project))
            {
                foreach (var access in file.Tree.GetRoot().DescendantNodes().OfType<MemberAccessExpressionSyntax>())
                {
                    var member = access.Name.Identifier.Text;
                    if (member is not ("Now" or "UtcNow" or "Today")) continue;

                    var owner = access.Expression.ToString();
                    if (owner is "DateTime" or "System.DateTime" or "DateTimeOffset" or "System.DateTimeOffset")
                        v.Add($"{file.RelativePath}:{SourceScanner.Line(access)}  {access}");
                }
            }

            Assert.True(v.Count == 0, "Use IClock instead of reading the system clock:\n" + string.Join("\n", v));
        }

        [Fact]
        public void Domain_has_no_public_setters_or_init_accessors()
        {
            var v = new List<string>();

            foreach (var file in SourceScanner.Files("UniCore.Domain"))
            {
                foreach (var prop in file.Tree.GetRoot().DescendantNodes().OfType<PropertyDeclarationSyntax>())
                {
                    if (!prop.Modifiers.Any(SyntaxKind.PublicKeyword)) continue;
                    if (prop.Modifiers.Any(SyntaxKind.StaticKeyword)) continue;

                    foreach (var acc in prop.AccessorList?.Accessors ?? default)
                    {
                        var isMutator = acc.IsKind(SyntaxKind.SetAccessorDeclaration) || acc.IsKind(SyntaxKind.InitAccessorDeclaration);
                        var restricted = acc.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)
                                                                || m.IsKind(SyntaxKind.ProtectedKeyword)
                                                                || m.IsKind(SyntaxKind.InternalKeyword));

                        if (isMutator && !restricted)
                            v.Add($"{file.RelativePath}:{SourceScanner.Line(prop)}  {prop.Identifier.Text}");
                    }
                }
            }

            Assert.True(v.Count == 0, "Domain state changes only through behaviour methods (private set):\n" + string.Join("\n", v));
        }

        [Fact]
        public void Domain_assembly_does_not_reference_Identity_packages()
        {
            var domain = typeof(UniCore.Domain.Common.Results.Result).Assembly;
            var refs = domain.GetReferencedAssemblies()
                .Select(r => r.Name ?? string.Empty)
                .Where(n => n.Contains("Identity", StringComparison.Ordinal) && !n.StartsWith("UniCore", StringComparison.Ordinal))
                .ToList();

            Assert.True(refs.Count == 0, "Domain must not reference Identity packages: " + string.Join(", ", refs));
        }

        // ---- scanner self-tests: prove the rules can actually fail ----

        [Fact]
        public void Scanner_finds_using_and_qualified_references()
        {
            var text = "using Microsoft.EntityFrameworkCore;\nclass A { Microsoft.AspNetCore.Http.HttpContext? C; }";
            var file = new SourceScanner.SourceFile("a.cs", "a.cs", text, CSharpSyntaxTree.ParseText(text));

            var names = SourceScanner.ReferencedNamespaces(file).Select(x => x.Name).ToList();

            Assert.Contains("Microsoft.EntityFrameworkCore", names);
            Assert.Contains("Microsoft.AspNetCore.Http.HttpContext", names);
        }

        [Theory]
        [InlineData("Microsoft.EntityFrameworkCore", "Microsoft.EntityFrameworkCore", true)]
        [InlineData("Microsoft.EntityFrameworkCore.Metadata", "Microsoft.EntityFrameworkCore", true)]
        [InlineData("Microsoft.EntityFrameworkCoreX", "Microsoft.EntityFrameworkCore", false)]
        [InlineData("System.Data", "System.Data", true)]
        [InlineData("System.DataSet", "System.Data", false)]
        public void Namespace_prefix_matching_respects_segment_boundaries(string name, string prefix, bool expected) =>
            Assert.Equal(expected, SourceScanner.StartsWithNamespace(name, prefix));
    }
}
