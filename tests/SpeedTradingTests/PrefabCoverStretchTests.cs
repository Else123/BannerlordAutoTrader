using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace SpeedTradingTests
{
    /// <summary>
    /// Gauntlet (v1.5.7, verified by decompile of Widget.OnMeasure, DefaultLayout and StackLayout.MeasureLinear) measures
    /// the children of a CoverChildren widget with the space offered to that widget, and a StretchToParent child takes
    /// all of it. A CoverChildren widget with a stretching child (typically a HintWidget tooltip overlay) therefore grows
    /// to the whole offered space on that axis instead of wrapping its content. A StackLayout then gives the following rows height 0 (T-0683).
    /// Rule: on each axis, a CoverChildren widget without a Max size must not have a child that stretches on that axis,
    /// directly or through a CoverChildren child that does.
    /// </summary>
    public class PrefabCoverStretchTests
    {
        private static readonly string[] Axes = { "Width", "Height" };

        internal static List<string> FindCoverStretch(string file, string xml)
        {
            var problems = new List<string>();
            XDocument doc = XDocument.Parse(xml, LoadOptions.SetLineInfo);
            foreach (string axis in Axes)
            {
                foreach (XElement top in WidgetChildren(doc.Root))
                {
                    Fills(file, top, axis, problems);
                }
            }

            return problems;
        }

        /// <summary>True when the widget ends up as large as the space offered to it on the axis.</summary>
        private static bool Fills(string file, XElement widget, string axis, List<string> problems)
        {
            string policy = (string)widget.Attribute(axis + "SizePolicy");
            var stretching = new List<XElement>();
            foreach (XElement child in WidgetChildren(widget))
            {
                if (Fills(file, child, axis, problems))
                {
                    stretching.Add(child);
                }
            }

            if (policy == "StretchToParent")
            {
                return true;
            }

            if (policy == "CoverChildren" && widget.Attribute("Max" + axis) == null && stretching.Count > 0)
            {
                problems.Add(file + ": " + Describe(widget) + " covers its children on " + axis + " but "
                    + string.Join(", ", stretching.Select(Describe)) + " takes the whole offered " + axis
                    + ", so this widget grows to it as well (give the child or this widget a Fixed " + axis + ")");
                return true;
            }

            return false;
        }

        /// <summary>Widget elements below the element, looking through Children/ItemTemplate and the Prefab/Window shell.</summary>
        private static IEnumerable<XElement> WidgetChildren(XElement parent)
        {
            foreach (XElement child in parent.Elements())
            {
                string tag = child.Name.LocalName;
                if (tag == "Constants" || tag == "Parameters" || tag == "Variables" || tag == "VisualDefinitions")
                {
                    continue;
                }

                if (tag == "Children" || tag == "ItemTemplate" || tag == "Window")
                {
                    foreach (XElement inner in WidgetChildren(child))
                    {
                        yield return inner;
                    }

                    continue;
                }

                yield return child;
            }
        }

        private static string Describe(XElement widget)
        {
            string name = (string)widget.Attribute("Id") ?? (string)widget.Attribute("DataSource") ?? (string)widget.Attribute("Text");
            return widget.Name.LocalName + (name == null ? string.Empty : " " + name)
                + " (line " + ((System.Xml.IXmlLineInfo)widget).LineNumber + ")";
        }

        [Fact]
        public void No_prefab_widget_covers_a_child_that_stretches_on_the_same_axis()
        {
            string gui = Path.Combine(RepoRoot(), "AutoTrader", "GUI");
            string[] files = Directory.GetFiles(gui, "*.xml", SearchOption.AllDirectories);
            Assert.NotEmpty(files);

            var problems = new List<string>();
            foreach (string f in files.OrderBy(x => x, StringComparer.Ordinal))
            {
                problems.AddRange(FindCoverStretch(Path.GetFileName(f), File.ReadAllText(f)));
            }

            Assert.True(problems.Count == 0, "CoverChildren widgets blown up by a stretching child:" + Environment.NewLine + string.Join(Environment.NewLine, problems));
        }

        [Fact]
        public void Checker_flags_the_overlay_shapes_and_accepts_the_safe_shapes()
        {
            // Typical shapes: tooltip overlay stretching inside a CoverChildren block, directly and one level down.
            const string tallBlock = "<Prefab><Window><Widget WidthSizePolicy=\"Fixed\" HeightSizePolicy=\"CoverChildren\"><Children>"
                + "<TextWidget WidthSizePolicy=\"Fixed\" HeightSizePolicy=\"CoverChildren\" />"
                + "<HintWidget WidthSizePolicy=\"StretchToParent\" HeightSizePolicy=\"StretchToParent\" />"
                + "</Children></Widget></Window></Prefab>";
            const string wideRow = "<Prefab><Window><ListPanel WidthSizePolicy=\"CoverChildren\" HeightSizePolicy=\"Fixed\"><Children>"
                + "<Widget WidthSizePolicy=\"StretchToParent\" HeightSizePolicy=\"StretchToParent\"><Children>"
                + "<HintWidget WidthSizePolicy=\"StretchToParent\" HeightSizePolicy=\"StretchToParent\" /></Children></Widget>"
                + "</Children></ListPanel></Window></Prefab>";

            // Safe: fixed-size parent, fixed overlay on the covered axis, bounded CoverChildren, item templates of fixed rows.
            const string safe = "<Prefab><Window><Widget WidthSizePolicy=\"StretchToParent\" HeightSizePolicy=\"StretchToParent\"><Children>"
                + "<Widget WidthSizePolicy=\"Fixed\" HeightSizePolicy=\"Fixed\"><Children><HintWidget WidthSizePolicy=\"StretchToParent\" HeightSizePolicy=\"StretchToParent\" /></Children></Widget>"
                + "<Widget WidthSizePolicy=\"CoverChildren\" HeightSizePolicy=\"Fixed\"><Children>"
                + "<HintWidget WidthSizePolicy=\"Fixed\" HeightSizePolicy=\"StretchToParent\" /></Children></Widget>"
                + "<Widget WidthSizePolicy=\"CoverChildren\" MaxWidth=\"300\" HeightSizePolicy=\"Fixed\"><Children>"
                + "<TextWidget WidthSizePolicy=\"StretchToParent\" HeightSizePolicy=\"StretchToParent\" /></Children></Widget>"
                + "<ListPanel WidthSizePolicy=\"StretchToParent\" HeightSizePolicy=\"CoverChildren\"><ItemTemplate>"
                + "<Widget WidthSizePolicy=\"StretchToParent\" HeightSizePolicy=\"Fixed\" /></ItemTemplate></ListPanel>"
                + "</Children></Widget></Window></Prefab>";

            List<string> tall = FindCoverStretch("x.xml", tallBlock);
            Assert.Single(tall);
            Assert.Contains("on Height", tall[0]);

            List<string> wide = FindCoverStretch("x.xml", wideRow);
            Assert.Single(wide);
            Assert.Contains("ListPanel", wide[0]);
            Assert.Contains("on Width", wide[0]);

            Assert.Empty(FindCoverStretch("x.xml", safe));
        }

        private static string RepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "AutoTrader", "src", "AutoTrader.csproj")))
                {
                    return dir;
                }

                dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            }

            throw new InvalidOperationException("repo root not found from " + AppContext.BaseDirectory);
        }
    }
}
