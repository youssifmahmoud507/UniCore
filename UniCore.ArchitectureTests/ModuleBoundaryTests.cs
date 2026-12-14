using System.Text.RegularExpressions;

namespace UniCore.ArchitectureTests
{
    /// <summary>
    /// Module boundary rules (Week 25).
    /// The Domain graph is strict. The Application graph is a ratchet: every cross-module edge that exists today
    /// is listed below, so a NEW edge fails the build until somebody adds it here on purpose (a reviewed decision).
    /// </summary>
    public class ModuleBoundaryTests
    {
        private static readonly Dictionary<string, string[]> ApprovedDomain = new()
        {
            ["Graduation"] = ["Students"],
            ["Transcripts"] = ["Students"],
            ["Workflow"] = ["Identity"],
        };

        private static readonly Dictionary<string, string[]> ApprovedApplication = new()
        {
            ["AcademicJobs"] = ["Attendance", "Graduation", "Transcripts"],
            ["AcademicRealtime"] = ["Communication"],
            ["Admissions"] = ["Identity"],
            ["Assessments"] = ["Courses", "Identity", "Offerings"],
            ["Attendance"] = ["Courses", "Documents", "Identity", "Offerings", "Registrations", "Students"],
            ["Calendar"] = ["Identity"],
            ["Communication"] = ["Courses", "Documents", "Identity", "Notifications", "Offerings", "Registrations", "Students", "University"],
            ["Courses"] = ["Curriculum", "Identity"],
            ["Curriculum"] = ["Identity"],
            ["Documents"] = ["Identity"],
            ["Examination"] = ["Attendance", "Courses", "Identity", "Offerings", "Registrations"],
            ["Finance"] = ["Identity", "Registrations", "Students"],
            ["Grading"] = ["Assessments", "Calendar", "Courses", "Identity", "Offerings", "Registrations", "Students", "Workflow"],
            ["Graduation"] = ["Calendar", "Courses", "Curriculum", "Finance", "Identity", "Students", "Transcripts"],
            ["Notifications"] = ["Communication", "Courses", "Offerings", "Registrations", "Scheduling", "Students", "Workflow"],
            ["Offerings"] = ["Courses", "Identity", "People"],
            ["People"] = ["Identity", "Students"],
            ["Registrations"] = ["Calendar", "Courses", "Curriculum", "Finance", "Identity", "Offerings", "Students"],
            ["Reporting"] = ["Identity"],
            ["Scheduling"] = ["Identity", "Offerings", "People", "Registrations"],
            ["StudentRequests"] = ["Calendar", "Identity", "Registrations", "Students", "Workflow"],
            ["StudentServices"] = ["Finance", "Grading", "Identity", "Students", "Transcripts", "Workflow"],
            ["Students"] = ["Audit", "Identity"],
            ["Transcripts"] = ["Courses", "Grading", "Identity", "Students"],
            ["University"] = ["Identity"],
            ["Workflow"] = ["Identity", "Notifications", "Students"],
        };

        /// <summary>Known dependency cycles inside Application. Accepted debt: no NEW cycle may appear.</summary>
        private static readonly string[][] AcceptedApplicationCycles =
        [
            ["Communication", "Notifications", "Workflow"],
            ["Finance", "Registrations"],
        ];

        /// <summary>Modules that only consume others: nothing may depend on them.</summary>
        private static readonly string[] ApplicationLeafModules =
            ["AcademicJobs", "AcademicRealtime", "Reporting", "StudentRequests", "StudentServices"];

        private static Dictionary<string, SortedSet<string>> BuildGraph(string layer, out List<string> namespaceMismatches)
        {
            var project = $"UniCore.{layer}";
            var pattern = new Regex($@"UniCore\.{layer}\.Modules\.(\w+)");
            var graph = new Dictionary<string, SortedSet<string>>();
            namespaceMismatches = [];

            foreach (var file in SourceScanner.Files(project))
            {
                var module = SourceScanner.ModuleOf(file.RelativePath, project);
                if (module is null) continue;

                graph.TryAdd(module, []);

                var declared = file.Tree.GetRoot().DescendantNodes()
                    .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.BaseNamespaceDeclarationSyntax>()
                    .Select(n => n.Name.ToString())
                    .ToList();

                var expected = $"UniCore.{layer}.Modules.{module}";
                foreach (var ns in declared)
                    if (!SourceScanner.StartsWithNamespace(ns, expected))
                        namespaceMismatches.Add($"{file.RelativePath}: namespace {ns} (expected {expected}[.*])");

                // Identifiers only: comments and strings are ignored, usings and qualified names are caught.
                foreach (var (name, _) in SourceScanner.ReferencedNamespaces(file))
                {
                    var m = pattern.Match(name);
                    if (m.Success && m.Groups[1].Value != module)
                        graph[module].Add(m.Groups[1].Value);
                }
            }

            return graph;
        }

        private static List<string> NewEdges(Dictionary<string, SortedSet<string>> actual, Dictionary<string, string[]> approved)
        {
            var result = new List<string>();

            foreach (var (module, deps) in actual)
            {
                approved.TryGetValue(module, out var allowed);

                foreach (var dep in deps.Where(d => allowed is null || !allowed.Contains(d)))
                    result.Add($"{module} -> {dep}");
            }

            return result;
        }

        private static List<List<string>> Cycles(Dictionary<string, SortedSet<string>> graph)
        {
            // Tarjan strongly connected components; any component with more than one module is a cycle.
            var index = new Dictionary<string, int>();
            var low = new Dictionary<string, int>();
            var stack = new Stack<string>();
            var onStack = new HashSet<string>();
            var cycles = new List<List<string>>();
            var counter = 0;

            void Visit(string v)
            {
                index[v] = low[v] = counter++;
                stack.Push(v);
                onStack.Add(v);

                if (graph.TryGetValue(v, out var deps))
                {
                    foreach (var w in deps)
                    {
                        if (!index.ContainsKey(w)) { Visit(w); low[v] = Math.Min(low[v], low[w]); }
                        else if (onStack.Contains(w)) low[v] = Math.Min(low[v], index[w]);
                    }
                }

                if (low[v] != index[v]) return;

                var component = new List<string>();
                string w2;
                do { w2 = stack.Pop(); onStack.Remove(w2); component.Add(w2); } while (w2 != v);

                if (component.Count > 1) cycles.Add([.. component.Order()]);
            }

            foreach (var v in graph.Keys.Order().ToList())
                if (!index.ContainsKey(v)) Visit(v);

            return [.. cycles.OrderBy(c => string.Join(",", c))];
        }

        // ---------------- Domain ----------------

        [Fact]
        public void Domain_module_namespaces_match_their_folder()
        {
            BuildGraph("Domain", out var mismatches);

            Assert.True(mismatches.Count == 0, string.Join("\n", mismatches));
        }

        [Fact]
        public void Domain_modules_depend_only_on_approved_modules()
        {
            var edges = NewEdges(BuildGraph("Domain", out _), ApprovedDomain);

            Assert.True(edges.Count == 0,
                "New Domain cross-module dependency. Domain modules should stay independent; if this is intended, add it to ApprovedDomain:\n"
                + string.Join("\n", edges));
        }

        [Fact]
        public void Domain_modules_have_no_cycles() =>
            Assert.Empty(Cycles(BuildGraph("Domain", out _)));

        // ---------------- Application ----------------

        [Fact]
        public void Application_module_namespaces_match_their_folder()
        {
            BuildGraph("Application", out var mismatches);

            Assert.True(mismatches.Count == 0, string.Join("\n", mismatches));
        }

        [Fact]
        public void Application_modules_add_no_unapproved_dependencies()
        {
            var edges = NewEdges(BuildGraph("Application", out _), ApprovedApplication);

            Assert.True(edges.Count == 0,
                "New Application cross-module dependency. Prefer an abstraction in Application.Common or a domain event; "
                + "if the edge is intended, add it to ApprovedApplication in ModuleBoundaryTests:\n" + string.Join("\n", edges));
        }

        [Fact]
        public void Application_has_no_new_dependency_cycles()
        {
            var actual = Cycles(BuildGraph("Application", out _));
            var accepted = AcceptedApplicationCycles.Select(c => string.Join(",", c.Order())).ToHashSet();

            var unexpected = actual.Where(c => !accepted.Contains(string.Join(",", c)))
                .Select(c => string.Join(" <-> ", c)).ToList();

            Assert.True(unexpected.Count == 0, "New module dependency cycle(s):\n" + string.Join("\n", unexpected));
        }

        [Fact]
        public void Application_leaf_modules_have_no_dependents()
        {
            var graph = BuildGraph("Application", out _);

            var violations = graph
                .SelectMany(kv => kv.Value.Where(d => ApplicationLeafModules.Contains(d)).Select(d => $"{kv.Key} -> {d}"))
                .ToList();

            Assert.True(violations.Count == 0,
                "Leaf modules (jobs, realtime, reporting, student requests/services) must not be depended on:\n"
                + string.Join("\n", violations));
        }

        [Fact]
        public void Every_Application_module_in_the_approved_map_exists_and_all_modules_are_covered()
        {
            var graph = BuildGraph("Application", out _);

            // A module missing from the approved map would silently get an empty allow-list only if it has no edges.
            var staleKeys = ApprovedApplication.Keys.Where(k => !graph.ContainsKey(k)).ToList();

            Assert.True(staleKeys.Count == 0, "Approved map lists modules that no longer exist: " + string.Join(", ", staleKeys));
            Assert.True(graph.Count >= 25, $"Scanner looks broken: only {graph.Count} Application modules found.");
        }

        // ---------------- self-tests ----------------

        [Fact]
        public void Cycle_detector_finds_cycles_and_ignores_acyclic_graphs()
        {
            var cyclic = new Dictionary<string, SortedSet<string>>
            {
                ["A"] = ["B"], ["B"] = ["C"], ["C"] = ["A"], ["D"] = ["A"],
            };
            var acyclic = new Dictionary<string, SortedSet<string>> { ["A"] = ["B"], ["B"] = ["C"], ["C"] = [] };

            var found = Cycles(cyclic);
            Assert.Single(found);
            Assert.Equal(new[] { "A", "B", "C" }, found[0].ToArray());
            Assert.Empty(Cycles(acyclic));
        }

        [Fact]
        public void New_edge_detector_reports_unlisted_dependencies()
        {
            var actual = new Dictionary<string, SortedSet<string>> { ["A"] = ["B", "C"], ["X"] = ["Y"] };
            var approved = new Dictionary<string, string[]> { ["A"] = ["B"] };

            Assert.Equal(new[] { "A -> C", "X -> Y" }, NewEdges(actual, approved).Order().ToArray());
        }
    }
}
