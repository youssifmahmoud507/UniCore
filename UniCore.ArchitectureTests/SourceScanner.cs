using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text.RegularExpressions;

namespace UniCore.ArchitectureTests
{
    /// <summary>
    /// Shared helpers for the source-based architecture rules (Week 25).
    /// Scans the .cs files of one project (Domain / Application / Api) with Roslyn.
    /// </summary>
    internal static class SourceScanner
    {
        public sealed record SourceFile(string Path, string RelativePath, string Text, SyntaxTree Tree);

        public static string Root { get; } = FindSolutionRoot() ?? string.Empty;

        public static IReadOnlyList<SourceFile> Files(string project)
        {
            Assert.True(Root.Length > 0, "Could not locate the solution root (UniCore.slnx / .sln).");

            var dir = Path.Combine(Root, project);
            Assert.True(Directory.Exists(dir), $"Project folder not found: {dir}");

            var result = new List<SourceFile>();

            foreach (var path in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                var n = path.Replace('\\', '/');
                if (n.Contains("/bin/") || n.Contains("/obj/")) continue;

                var text = File.ReadAllText(path);
                result.Add(new SourceFile(path, Path.GetRelativePath(Root, path).Replace('\\', '/'), text,
                    CSharpSyntaxTree.ParseText(text, path: path)));
            }

            return result;
        }

        /// <summary>Namespaces imported with `using` (plain, static and global) plus fully-qualified names written in code.</summary>
        public static IEnumerable<(string Name, int Line)> ReferencedNamespaces(SourceFile file)
        {
            var root = file.Tree.GetRoot();

            foreach (var u in root.DescendantNodes().OfType<UsingDirectiveSyntax>())
            {
                if (u.Name is null) continue;
                yield return (u.Name.ToString(), Line(u));
            }

            foreach (var q in root.DescendantNodes().OfType<QualifiedNameSyntax>()
                         .Where(q => q.Parent is not QualifiedNameSyntax && q.Parent is not UsingDirectiveSyntax
                                     && q.Parent is not NamespaceDeclarationSyntax
                                     && q.Parent is not FileScopedNamespaceDeclarationSyntax))
            {
                yield return (q.ToString(), Line(q));
            }

            // Fully-qualified names used as expressions, e.g. UniCore.Application.Modules.X.Type.Method()
            foreach (var m in root.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                         .Where(m => m.Parent is not MemberAccessExpressionSyntax))
            {
                yield return (m.ToString(), Line(m));
            }
        }

        public static string? ModuleOf(string relativePath, string project)
        {
            var m = Regex.Match(relativePath, $"^{Regex.Escape(project)}/Modules/([^/]+)/");
            return m.Success ? m.Groups[1].Value : null;
        }

        public static int Line(SyntaxNode node) => node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

        public static bool StartsWithNamespace(string name, string prefix) =>
            name == prefix || name.StartsWith(prefix + ".", StringComparison.Ordinal);

        private static string? FindSolutionRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);

            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "UniCore.slnx")) || File.Exists(Path.Combine(dir.FullName, "UniCore.sln")))
                    return dir.FullName;

                dir = dir.Parent;
            }

            return null;
        }
    }
}
