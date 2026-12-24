using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Mapsicle.Docs.Tests
{
    /// <summary>
    /// README.md is packed into every NuGet package, and NuGet renders it under stricter rules
    /// than GitHub does.
    /// </summary>
    /// <remarks>
    /// The logo was an <c>img</c> tag with a relative source. GitHub rendered it. NuGet does not
    /// allow raw HTML, so the tag itself appeared as text at the top of the package page, and the
    /// relative path would not have resolved there in any case. Nothing caught it because nothing
    /// looks at the README the way NuGet does, and it is only visible after publishing.
    /// </remarks>
    public class PackedReadmeTests
    {
        private static string Readme()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Mapsicle.sln")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            var path = Path.Combine(dir!.FullName, "README.md");
            Assert.True(File.Exists(path), $"README.md not found from {AppContext.BaseDirectory}");
            return File.ReadAllText(path);
        }

        [Fact]
        public void TheReadmeCarriesNoRawHtml()
        {
            // Deliberately narrow: block-level and inline tags NuGet drops, rather than anything
            // between angle brackets, because prose legitimately contains things like List<T>.
            var tags = Regex.Matches(Readme(), @"</?(img|div|span|br|p|table|tr|td|th|h[1-6]|a|b|i|center|font)\b[^>]*>",
                RegexOptions.IgnoreCase);

            Assert.True(tags.Count == 0,
                "NuGet strips raw HTML and shows the tag as text. Found: "
                + string.Join(", ", System.Linq.Enumerable.Select(tags, m => m.Value)));
        }

        [Fact]
        public void EveryImageUsesAnAbsoluteUrl()
        {
            // A relative path resolves on GitHub and resolves to nothing on nuget.org.
            foreach (Match image in Regex.Matches(Readme(), @"!\[[^\]]*\]\(([^)]+)\)"))
            {
                var url = image.Groups[1].Value;
                Assert.True(url.StartsWith("https://", StringComparison.Ordinal),
                    $"Image '{url}' is not absolute, so it will not render on nuget.org.");
            }
        }

        [Fact]
        public void TheReadmeReferencesAtLeastOneImage()
        {
            // A positive control. Without it both tests above pass on a README with no images,
            // which is exactly the state a careless fix would leave behind.
            Assert.Matches(@"!\[[^\]]*\]\(https://", Readme());
        }
        /// <summary>Every package that ships is listed in the README, and installable from it.</summary>
        /// <remarks>
        /// 2.2.0 shipped Mapsicle.SourceGen, the whole point of the release, and it appeared in
        /// neither the package table nor the install list. Someone reading the README top to bottom
        /// would not have learned the package existed. Mapsicle.DependencyInjection had been in the
        /// table without an install line for longer than that.
        ///
        /// Read from the projects rather than from a list kept by hand, because a list kept by hand
        /// is what was already wrong.
        ///
        /// The name checked is <c>PackageId</c> where the project declares one, because that is what
        /// a reader types after <c>dotnet add package</c>. A first version used the directory name,
        /// which is the same string today and would quietly check the wrong one the day a project is
        /// renamed or its id set apart from its folder.
        ///
        /// The count assertion is not decoration. A test that walks a directory and finds nothing
        /// passes: break the search and this reports success while checking no packages at all,
        /// which is the shape of decorative gate this repository has now found four times.
        /// </remarks>
        [Fact]
        public void EveryPackableProjectIsInTheReadme()
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "Mapsicle.sln")))
            {
                root = root.Parent;
            }

            Assert.NotNull(root);

            var readme = Readme();
            var missing = new System.Collections.Generic.List<string>();
            var checkedPackages = 0;

            var source = new DirectoryInfo(Path.Combine(root!.FullName, "src"));
            Assert.True(source.Exists, $"no src directory found from {AppContext.BaseDirectory}");

            foreach (var csproj in source.GetFiles("*.csproj", SearchOption.AllDirectories))
            {
                var text = File.ReadAllText(csproj.FullName);

                if (Regex.IsMatch(text, @"<IsPackable>\s*false\s*</IsPackable>", RegexOptions.IgnoreCase)) continue;

                var declared = Regex.Match(text, @"<PackageId>\s*([^<\s]+)\s*</PackageId>");
                var package = declared.Success
                    ? declared.Groups[1].Value
                    : Path.GetFileNameWithoutExtension(csproj.Name);

                checkedPackages++;

                if (!readme.Contains($"| **{package}**", StringComparison.Ordinal))
                {
                    missing.Add($"{package} is not in the package table");
                }

                var addLine = Regex.IsMatch(readme, @"^dotnet add package " + Regex.Escape(package) + @"\s*$", RegexOptions.Multiline);

                // NuGet refuses to add a tool as a reference, so that line would be a wrong instruction.
                if (Regex.IsMatch(text, @"<PackAsTool>\s*true\s*</PackAsTool>", RegexOptions.IgnoreCase))
                {
                    if (addLine)
                    {
                        missing.Add($"{package} is a tool and the readme says to add it as a package");
                    }

                    if (!Regex.IsMatch(readme, @"^dotnet tool install --global " + Regex.Escape(package) + @"\s*$", RegexOptions.Multiline))
                    {
                        missing.Add($"{package} is a tool and has no tool install line");
                    }
                }
                else if (!addLine)
                {
                    missing.Add($"{package} has no install line");
                }
            }

            Assert.True(checkedPackages >= 10,
                $"only {checkedPackages} packages were discovered under src, so this check is not "
                + "looking at what it thinks it is looking at");

            Assert.True(missing.Count == 0,
                "these packages ship and the README does not tell anyone:\n  " + string.Join("\n  ", missing));
        }

        /// <summary>The licence is stated in four places and they all have to agree.</summary>
        /// <remarks>
        /// Section 1 of CLAUDE.md opens on the licence and says a claim nothing checks is a claim
        /// that quietly stops being true. Nothing checked this one. The project moved from MPL-2.0 to
        /// MIT across a LICENSE file, the package metadata that stamps every shipped package, a
        /// README badge and the README footer, and the failure mode of missing one is a package whose
        /// nuspec and whose LICENSE disagree about what the user is allowed to do.
        /// </remarks>
        [Fact]
        public void TheLicenceAgreesEverywhereItIsStated()
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "Mapsicle.sln")))
            {
                root = root.Parent;
            }

            Assert.NotNull(root);

            var licence = File.ReadAllText(Path.Combine(root!.FullName, "LICENSE"));
            var props = File.ReadAllText(Path.Combine(root.FullName, "src", "Directory.Build.props"));
            var readme = Readme();

            var disagreements = new System.Collections.Generic.List<string>();

            if (!licence.TrimStart().StartsWith("MIT License", StringComparison.Ordinal))
            {
                disagreements.Add("LICENSE does not begin with the MIT licence");
            }

            if (!props.Contains("<PackageLicenseExpression>MIT</PackageLicenseExpression>", StringComparison.Ordinal))
            {
                disagreements.Add("src/Directory.Build.props does not stamp MIT onto the packages");
            }

            // The props file sets the default and any project may override it, so the effective value
            // per package is what matters. Reading the shared file alone would pass while one package
            // shipped under a different licence.
            foreach (var csproj in new DirectoryInfo(Path.Combine(root.FullName, "src")).GetFiles("*.csproj", SearchOption.AllDirectories))
            {
                var text = File.ReadAllText(csproj.FullName);
                var expression = Regex.Match(text, @"<PackageLicenseExpression>\s*([^<\s]+)\s*</PackageLicenseExpression>");

                if (expression.Success && expression.Groups[1].Value != "MIT")
                {
                    disagreements.Add($"{csproj.Name} overrides the licence with {expression.Groups[1].Value}");
                }

                if (text.Contains("<PackageLicenseFile>", StringComparison.Ordinal))
                {
                    disagreements.Add($"{csproj.Name} sets PackageLicenseFile, which overrides the expression");
                }
            }

            if (!readme.Contains("License-MIT", StringComparison.Ordinal))
            {
                disagreements.Add("the README badge does not say MIT");
            }

            // The footer states it a second time, and is the half a search and replace misses.
            if (!readme.Contains("MIT License \u00a9", StringComparison.Ordinal))
            {
                disagreements.Add("the README footer does not say MIT License");
            }

            if (readme.Contains("MPL", StringComparison.Ordinal) || licence.Contains("Mozilla Public", StringComparison.Ordinal))
            {
                disagreements.Add("a reference to the previous licence survives in the README or LICENSE");
            }

            Assert.True(disagreements.Count == 0,
                "the licence does not agree with itself:\n  " + string.Join("\n  ", disagreements));
        }

    }
}
