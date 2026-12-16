// Copyright (c) 2024, gipSoft d.o.o.
// Licensed under the GNU GPLv3 License. See LICENSE file in the project root for full license information.
// ***********************************************************************
// Assembly         : gip.core.datamodel
// Author           : DLisak
// Created          : 10-16-2012
//
// Last Modified By : DLisak
// Last Modified On : 01-14-2013
// ***********************************************************************
// <copyright file="ACClassDesign.cs" company="gip mbh, Oftersheim, Germany">
//     Copyright (c) gip mbh, Oftersheim, Germany. All rights reserved.
// </copyright>
// <summary></summary>
// ***********************************************************************
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.IO;
using System.Xml;
using System.Runtime.Serialization;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations.Schema;
using SkiaSharp;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace gip.core.datamodel
{
    public static partial class XAMLConversionHelper
    {
        /// <summary>
        /// Converts WPF XAML to Avalonia XAML using namespace mappings and find/replace patterns.
        /// This is a unified conversion method used by both ACClassDesign and VBUserACClassDesign.
        /// </summary>
        /// <param name="wpfXaml">The WPF XAML string to convert</param>
        /// <returns>Converted Avalonia XAML string</returns>
        public static string ConvertWpfToAvaloniaXaml(string wpfXaml)
        {
            if (string.IsNullOrEmpty(wpfXaml))
                return wpfXaml;

            // Convert SciChart-based layouts (VBSciChartSurface) to OxyPlot-based
            // Avalonia layouts (VBChartPlotter) before the generic namespace replacement.
            string avaloniaXAML = ConvertSciChartToOxyPlot(wpfXaml);
            avaloniaXAML = CheckOrUpdateNamespaceInLayout(avaloniaXAML);
            
            // Apply namespace mappings
            foreach (var tuple in ACxmlnsResolver.C_AvaloniaNamespaceMapping)
            {
                avaloniaXAML = avaloniaXAML?.Replace(tuple.WpfNamespace, tuple.AvaloniaNamespace);
            }
            
            // Apply regex and string replacements
            foreach (var tuple in C_AvaloniaFindAndReplace)
            {
                if (tuple.IsRegex)
                {
                    avaloniaXAML = Regex.Replace(avaloniaXAML ?? "", tuple.WpfPattern, tuple.AvaloniaReplacement, RegexOptions.Singleline | RegexOptions.IgnoreCase);
                }
                else
                {
                    avaloniaXAML = avaloniaXAML?.Replace(tuple.WpfPattern, tuple.AvaloniaReplacement);
                }
            }
            
            // Handle xmlns removal: split at first root element close, process child content only
            // This preserves xmlns on root element but removes from child elements
            if (!string.IsNullOrEmpty(avaloniaXAML))
            {
                // Find the end of the first root element tag (after all xmlns declarations)
                // Pattern matches up to first real element tag (not XML declarations like <?xml...?>)
                var rootEndMatch = Regex.Match(avaloniaXAML, @"^([\s\S]*?<[a-zA-Z][\w:]*[^>]*?>)([\s\S]*)$");
                if (rootEndMatch.Success)
                {
                    string rootPart = rootEndMatch.Groups[1].Value;
                    string childContent = rootEndMatch.Groups[2].Value;
                    
                    // Remove all xmlns declarations from child content only
                    childContent = Regex.Replace(childContent, @"\s+xmlns:?\w*=""[^""]*""", "", RegexOptions.IgnoreCase);
                    
                    // Remove attributes' namespace prefix for prefixes used by element names (e.g. vb: in <vb:VBButton vb:VBContent="...">).
                    // This also covers unprefixed roots like <Grid ...> where the first prefixed element appears in child content.
                    // We skip x/xml/xmlns to preserve standard XAML/XML behavior.
                    var elementPrefixMatches = Regex.Matches(rootPart + childContent, @"<([a-zA-Z][\w.]*)\:[a-zA-Z][\w.]*");
                    var elementPrefixes = elementPrefixMatches
                        .Cast<Match>()
                        .Select(m => m.Groups[1].Value)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .Where(prefix =>
                            !string.Equals(prefix, "x", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(prefix, "xml", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(prefix, "xmlns", StringComparison.OrdinalIgnoreCase));

                    foreach (string elementPrefix in elementPrefixes)
                    {
                        // Pattern matches the prefix only if the attribute name does NOT contain a dot.
                        // This ensures simple attributes like vb:VBContent become VBContent,
                        // but attached properties like vb:VBDockingManager.IsCloseableBSORoot are preserved.
                        string prefixAttrPattern = @"(\s+)" + Regex.Escape(elementPrefix) + @":([\w]+)(=)";
                        rootPart = Regex.Replace(rootPart, prefixAttrPattern, "$1$2$3", RegexOptions.IgnoreCase);
                        childContent = Regex.Replace(childContent, prefixAttrPattern, "$1$2$3", RegexOptions.IgnoreCase);
                    }

                    avaloniaXAML = rootPart + childContent;
                }
            }

            // Convert decimal CenterX/Y to percentage (e.g., 0.669 -> 67)
            // This handles the conversion from WPF's 0.0-1.0 coordinate system to Avalonia's percentage-based values where required
            avaloniaXAML = Regex.Replace(avaloniaXAML ?? "", @"\b(Center[XY])=""0\.(\d+)""", m =>
            {
                string attr = m.Groups[1].Value;
                string decimals = m.Groups[2].Value;
                if (double.TryParse("0." + decimals, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double val))
                {
                    int percent = (int)Math.Round(val * 100);
                    return $"{attr}=\"{percent}\"";
                }
                return m.Value;
            }, RegexOptions.IgnoreCase);

            // Convert decimal StartPoint/EndPoint to percentage (e.g., 0.46,1.0 -> 46%,100%)
            // This handles the conversion of relative points in brushes to percentage-based strings required for Avalonia
            avaloniaXAML = Regex.Replace(avaloniaXAML ?? "", @"\b(StartPoint|EndPoint)=""([^""]+)""", m =>
            {
                string attr = m.Groups[1].Value;
                string points = m.Groups[2].Value;
                var coords = points.Split(',');
                if (coords.Length == 2)
                {
                    if (double.TryParse(coords[0], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double x) &&
                        double.TryParse(coords[1], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double y))
                    {
                        int px = (int)Math.Round(x * 100);
                        int py = (int)Math.Round(y * 100);
                        return $"{attr}=\"{px}%,{py}%\"";
                    }
                }
                return m.Value;
            }, RegexOptions.IgnoreCase);

            // Avalonia expects RadialGradientBrush radii/origin/center in percent notation.
            avaloniaXAML = ConvertRadialGradientBrushValuesToPercent(avaloniaXAML);

            // Convert WPF resource dictionary includes to Avalonia ResourceInclude + avares:// URI syntax.
            avaloniaXAML = ConvertResourceDictionarySourceToResourceInclude(avaloniaXAML);

            // Convert WPF pack-style AssemblyResource attribute values (VBStaticResource extension)
            // to absolute avares:// URIs. Runtime-loaded layouts have no BaseUri, so relative
            // URIs fail with "Cannot load relative Uri when BaseUri is null".
            avaloniaXAML = ConvertAssemblyResourceAttributes(avaloniaXAML);

            // Convert WPF pack-style Source attribute values (e.g. Image.Source="/gip.core.layoutengine;Component/Images/alarmChild.png")
            // to absolute avares:// URIs (avares://gip.core.layoutengine.avui/Images/alarmChild.png).
            avaloniaXAML = ConvertSourceAttributesToAvares(avaloniaXAML);

            // Avalonia DataTemplate has no Resources property. Move WPF template resources
            // to the owning control so StaticResource lookups remain available.
            avaloniaXAML = MoveDataTemplateResourcesToOwner(avaloniaXAML);

            // WPF allows implicit style keys by TargetType inside Resources. Avalonia requires an
            // explicit x:Key, so add x:Key="{x:Type ...}" to keyless ControlTheme elements
            // inside *.Resources property elements.
            avaloniaXAML = AddImplicitKeysToResourceControlThemes(avaloniaXAML);
            avaloniaXAML = AddBasedOnToKeyedResourceControlThemes(avaloniaXAML);

            // Avalonia parser is strict for VBBinding argument names.
            // Convert {vb:VBBinding vb:VBContent=...} -> {vb:VBBinding VBContent=...}.
            avaloniaXAML = RemovePrefixedVBBindingParameterNames(avaloniaXAML);

            // RelativeTransform was renamed to Transform for Avalonia brushes.
            // Convert both attribute usage and *.RelativeTransform property elements.
            avaloniaXAML = ConvertRelativeTransformsToTransforms(avaloniaXAML);

            // Convert WPF ComboBox attributes to Avalonia equivalents:
            // SelectedValuePath -> SelectedValueBinding, DisplayMemberPath -> *.ItemTemplate.
            avaloniaXAML = ConvertComboBoxSelectionAttributes(avaloniaXAML);

            // Convert WPF Popup attributes to Avalonia equivalents:
            // StaysOpen="False" -> IsLightDismissEnabled="True", remove PopupAnimation.
            avaloniaXAML = ConvertPopupAttributes(avaloniaXAML);

            // Convert DataGridTextColumn.ElementStyle to supported VBDataGridTextColumn attributes.
            avaloniaXAML = ConvertDataGridTextColumnElementStyle(avaloniaXAML);

            // WPF permits namespace-qualified regular properties in styles, e.g.
            // Property="vb:WidthContent". Avalonia resolves Setter properties against
            // the TargetType and expects the unqualified regular property name.
            avaloniaXAML = NormalizeStylePropertyReferences(avaloniaXAML);

            // Rename WPF DataGrid column *.EditingElementStyle property elements so they
            // resolve on the VBDataGridTextColumn type instead of the WPF owner type.
            avaloniaXAML = ConvertDataGridColumnEditingElementStyle(avaloniaXAML);

            // Remove WPF DataGrid virtualization attributes not used by Avalonia.
            avaloniaXAML = RemoveUnsupportedVirtualizationAttributes(avaloniaXAML);

            // The Avalonia Dock ProportionalStackPanel throws when measured with infinite
            // space (e.g. inside a ScrollViewer or DockPanel). Constrain VBDockingManager
            // instances in such containers with a MaxHeight.
            avaloniaXAML = ConstrainDockingManagerInInfiniteContainers(avaloniaXAML);

            // Convert WPF Line coordinates to Avalonia points:
            // <Line X1="0" Y1="6" X2="60" Y2="6" ... /> -> <Line StartPoint="0,6" EndPoint="60,6" ... />
            // Run after StartPoint/EndPoint percentage conversion to avoid treating line coordinates as percentages.
            avaloniaXAML = ConvertLineCoordinatesToStartEndPoint(avaloniaXAML);

            // Avalonia Shape has StrokeLineCap (single value) instead of WPF's
            // StrokeStartLineCap/StrokeEndLineCap pair.
            avaloniaXAML = ConvertStrokeStartEndLineCapToStrokeLineCap(avaloniaXAML);

            // Convert WPF-style trigger blocks embedded in *.Style property elements into
            // Xaml.Behaviors-based triggers and copy default Setter values to owner attributes.
            avaloniaXAML = ConvertControlThemeTriggersToBehaviors(avaloniaXAML);

            // WPF triggers revert their setters when the trigger condition becomes false.
            // The Xaml.Behaviors DataTriggerBehavior/MultiDataTriggerBehavior only revert
            // their reversible actions when RevertOnFalse=true, which must therefore be forced
            // on every converted trigger behavior (auto-detected property availability).
            avaloniaXAML = ForceRevertOnFalseOnBehaviors(avaloniaXAML);

            // Convert WPF ControlTemplate.Triggers blocks into Avalonia nested styles
            // (ControlTemplate has no Triggers property in Avalonia).
            avaloniaXAML = ConvertControlTemplateTriggers(avaloniaXAML);

            // Convert WPF element-level event triggers with storyboards
            // (<Border.Triggers><EventTrigger RoutedEvent="Border.Loaded"><BeginStoryboard>...)
            // into Xaml.Behaviors EventTriggerBehavior + BeginAnimationAction. Avalonia elements
            // have no Triggers property and no BeginStoryboard/Storyboard infrastructure.
            avaloniaXAML = ConvertElementEventTriggerStoryboards(avaloniaXAML);

            // WPF RenderTransformOrigin is always relative (0..1); Avalonia interprets plain
            // numbers as absolute pixels, so the value must be written with '%' units.
            avaloniaXAML = SetWpfRenderTransformOriginDefaults(avaloniaXAML);
            avaloniaXAML = ConvertRenderTransformOrigin(avaloniaXAML);

            // Convert WPF InputScope / InputMethod.InputScope attributes to Avalonia's
            // TextInputOptions.ContentType attached property (on-screen keyboard layout).
            avaloniaXAML = ConvertInputScopeToTextInputOptions(avaloniaXAML);

            // Convert WPF Panel.ZIndex to Avalonia ZIndex. In Avalonia ZIndex is a direct
            // property on Visual (not an attached property on Panel), so Panel.ZIndex fails
            // XAML compilation while plain ZIndex works on any control.
            avaloniaXAML = ConvertPanelZIndexToZIndex(avaloniaXAML);

            // Remove WPF IsItemsHost attributes from panels. Avalonia's Panel.IsItemsHost is
            // internal and the runtime XAML compiler emits a call to its setter, which fails
            // with MethodAccessException. In Avalonia the panel of an ItemsPanelTemplate is
            // the items host automatically; in ControlTemplates an explicit <ItemsPresenter/>
            // is used instead.
            avaloniaXAML = RemoveIsItemsHostAttributes(avaloniaXAML);

            // Remove WPF-only attributes that have no Avalonia equivalent (e.g.
            // SnapsToDevicePixels). Avalonia always renders with pixel snapping, so these
            // attributes are simply dropped instead of failing the XAML load.
            avaloniaXAML = RemoveWpfOnlyAttributes(avaloniaXAML);

            // Convert WPF *.LayoutTransform property elements to Avalonia LayoutTransformControl wrappers.
            // WPF: <TextBlock><TextBlock.LayoutTransform><RotateTransform/></TextBlock.LayoutTransform></TextBlock>
            // Avalonia: <LayoutTransformControl><LayoutTransformControl.LayoutTransform><RotateTransform/></LayoutTransformControl.LayoutTransform><TextBlock></TextBlock></LayoutTransformControl>
            avaloniaXAML = ConvertLayoutTransformToLayoutTransformControl(avaloniaXAML);

            // Remove CenterX/CenterY from ScaleTransform elements (not supported by Avalonia ScaleTransform).
            avaloniaXAML = RemoveScaleTransformCenterProperties(avaloniaXAML);

            // Apply regex and string replacements
            foreach (var tuple in C_AvaloniaPostFindAndReplace)
            {
                if (tuple.IsRegex)
                {
                    avaloniaXAML = Regex.Replace(avaloniaXAML ?? "", tuple.WpfPattern, tuple.AvaloniaReplacement, RegexOptions.Singleline | RegexOptions.IgnoreCase);
                }
                else
                {
                    avaloniaXAML = avaloniaXAML?.Replace(tuple.WpfPattern, tuple.AvaloniaReplacement);
                }
            }

            // Wrap Control elements inside ToolTip.Tip Setter.Value in <Template>.
            avaloniaXAML = WrapToolTipTipInTemplate(avaloniaXAML);

            // Produce well-formed, indented XML output.
            avaloniaXAML = FormatXaml(avaloniaXAML);

            return avaloniaXAML;
        }

        /// <summary>
        /// The OxyPlot.Avalonia XML namespace. The clr-namespace form is used because it
        /// is reliably resolved by the runtime XamlReader (XamlReader.Load), matching
        /// hand-written Avalonia layouts.
        /// </summary>
        private const string OxyPlotNamespace = "clr-namespace:OxyPlot.Avalonia;assembly=OxyPlot.Avalonia";

        /// <summary>
        /// The iPlus layout-engine XML namespace (WPF variant). VBChartPlotter is emitted
        /// in this namespace; the generic namespace mapping later rewrites it to the
        /// Avalonia variant (http://www.iplus-framework.com/axaml).
        /// </summary>
        private const string IPlusLayoutNamespace = "http://www.iplus-framework.com/xaml";

        /// <summary>
        /// Converts WPF SciChart layouts (VBSciChartSurface with SciChart axes, renderable
        /// series and chart modifiers) into Avalonia OxyPlot layouts (VBChartPlotter with
        /// oxy:DateTimeAxis/oxy:LinearAxis and oxy:LineSeries).
        /// Features without an OxyPlot equivalent (chart modifiers, tick/axis brushes,
 /// digital lines, ...) are dropped.
        /// If the XAML contains no VBSciChartSurface, it is returned unchanged.
        /// </summary>
        /// <param name="wpfXaml">The WPF XAML string</param>
        /// <returns>Converted XAML string</returns>
        private static string ConvertSciChartToOxyPlot(string wpfXaml)
        {
            if (string.IsNullOrWhiteSpace(wpfXaml) || wpfXaml.IndexOf("VBSciChartSurface", StringComparison.OrdinalIgnoreCase) < 0)
                return wpfXaml;

            try
            {
                var doc = new XmlDocument();
                doc.LoadXml(wpfXaml);

                var surfaces = doc.SelectNodes("//*[local-name() = 'VBSciChartSurface']");
                if (surfaces == null || surfaces.Count == 0)
                    return wpfXaml;

                foreach (var surfaceNode in surfaces.OfType<XmlElement>().ToList())
                {
                    ConvertSciChartSurface(doc, surfaceNode);
                }

                return doc.OuterXml;
            }
            catch
            {
                // On any structural problem return the original XAML; the generic
                // conversion pipeline continues with the unconverted document.
                return wpfXaml;
            }
        }

        private static void ConvertSciChartSurface(XmlDocument doc, XmlElement surface)
        {
            // Determine the prefix/namespace used for iPlus layout controls. The SciChart
            // namespace (http://www.iplus-framework.com/scichart/xaml) must NOT be used,
            // so only an exact match of the layout namespace qualifies; otherwise fall
            // back to the vb prefix on the root or the default.
            string iplusNs = IPlusLayoutNamespace;
            string iplusPrefix = "vb";
            if (string.Equals(surface.NamespaceURI, IPlusLayoutNamespace, StringComparison.Ordinal))
            {
                iplusNs = surface.NamespaceURI;
                iplusPrefix = surface.Prefix;
            }
            else
            {
                string vbNs = doc.DocumentElement?.GetAttribute("xmlns:vb");
                if (!string.IsNullOrEmpty(vbNs))
                    iplusNs = vbNs;
            }

            // Ensure the root element declares the OxyPlot namespace. It must be declared
            // on the root because the generic conversion pipeline strips xmlns declarations
            // from child elements.
            string oxyPrefix = EnsureNamespaceDeclaration(doc, OxyPlotNamespace, "oxy");

            var axesProperty = doc.CreateElement(iplusPrefix, "VBChartPlotter.Axes", iplusNs);
            var seriesProperty = doc.CreateElement(iplusPrefix, "VBChartPlotter.Series", iplusNs);
            bool hasAxes = false;
            bool hasSeries = false;

            // Rename the surface element and its PropertyLogItems property element.
            surface = RenameElement(doc, surface, iplusPrefix, "VBChartPlotter", iplusNs);

            foreach (var child in surface.ChildNodes.OfType<XmlElement>().ToList())
            {
                string localName = child.LocalName;
                int dotIndex = localName.IndexOf('.');
                string propertyName = dotIndex >= 0 ? localName.Substring(dotIndex + 1) : localName;

                switch (propertyName)
                {
                    case "PropertyLogItems":
                        // Keep the VBChartItem list; only rename the property element owner.
                        RenameElement(doc, child, iplusPrefix, "VBChartPlotter.PropertyLogItems", iplusNs);
                        break;

                    case "XAxis":
                        foreach (var axis in child.ChildNodes.OfType<XmlElement>().ToList())
                        {
                            var converted = ConvertSciChartAxis(doc, oxyPrefix, axis, isXAxis: true);
                            if (converted != null)
                            {
                                axesProperty.AppendChild(converted);
                                hasAxes = true;
                            }
                        }
                        surface.RemoveChild(child);
                        break;

                    case "YAxes":
                        foreach (var axis in child.ChildNodes.OfType<XmlElement>().ToList())
                        {
                            var converted = ConvertSciChartAxis(doc, oxyPrefix, axis, isXAxis: false);
                            if (converted != null)
                            {
                                axesProperty.AppendChild(converted);
                                hasAxes = true;
                            }
                        }
                        surface.RemoveChild(child);
                        break;

                    case "RenderableSeries":
                        foreach (var series in child.ChildNodes.OfType<XmlElement>().ToList())
                        {
                            var converted = ConvertSciChartSeries(doc, oxyPrefix, series);
                            if (converted != null)
                            {
                                seriesProperty.AppendChild(converted);
                                hasSeries = true;
                            }
                        }
                        surface.RemoveChild(child);
                        break;

                    default:
                        // ChartModifier and all other SciChart-specific property elements
                        // have no OxyPlot equivalent and are dropped.
                        surface.RemoveChild(child);
                        break;
                }
            }

            if (hasAxes)
                surface.AppendChild(axesProperty);
            if (hasSeries)
                surface.AppendChild(seriesProperty);
        }

        /// <summary>
        /// Converts a SciChart axis element (DateTimeAxis/NumericAxis/...) to an
        /// OxyPlot DateTimeAxis/LinearAxis. Unsupported attributes are dropped.
        /// </summary>
        private static XmlElement ConvertSciChartAxis(XmlDocument doc, string oxyPrefix, XmlElement axis, bool isXAxis)
        {
            string localName = axis.LocalName;
            string oxyName;
            if (localName.Contains("DateTime"))
                oxyName = "DateTimeAxis";
            else if (localName.Contains("TimeSpan"))
                oxyName = "TimeSpanAxis";
            else if (localName.Contains("Log"))
                oxyName = "LogarithmicAxis";
            else
                oxyName = "LinearAxis";

            var result = doc.CreateElement(oxyPrefix, oxyName, OxyPlotNamespace);

            foreach (var attr in axis.Attributes.OfType<XmlAttribute>())
            {
                string value = attr.Value;
                switch (attr.LocalName)
                {
                    case "Id":
                        result.SetAttribute("Key", value);
                        break;
                    case "AxisTitle":
                        result.SetAttribute("Title", value);
                        break;
                    case "AxisAlignment":
                        result.SetAttribute("Position", value);
                        break;
                    case "IsVisible":
                        result.SetAttribute("IsAxisVisible", value);
                        break;
                    case "Visible":
                        result.SetAttribute("IsAxisVisible", string.Equals(value, "True", StringComparison.OrdinalIgnoreCase) ? "True" : "False");
                        break;
                    // TickTextBrush, BorderBrush, BorderThickness, DrawLabels, TitleColor,
                    // MajorGridlineColor etc. have no direct OxyPlot XAML equivalent -> dropped.
                }
            }

            // OxyPlot axes have no default position matching the SciChart usage:
            // X axes go to the bottom, Y axes to the left unless specified.
            if (!result.HasAttribute("Position"))
                result.SetAttribute("Position", isXAxis ? "Bottom" : "Left");

            return result;
        }

        /// <summary>
        /// Converts a SciChart renderable series element (FastLineRenderableSeries/...)
        /// to an OxyPlot LineSeries. Unsupported attributes are dropped.
        /// </summary>
        private static XmlElement ConvertSciChartSeries(XmlDocument doc, string oxyPrefix, XmlElement series)
        {
            var result = doc.CreateElement(oxyPrefix, "LineSeries", OxyPlotNamespace);

            foreach (var attr in series.Attributes.OfType<XmlAttribute>())
            {
                string value = attr.Value;
                switch (attr.LocalName)
                {
                    case "Stroke":
                    case "SeriesColor":
                        result.SetAttribute("Color", value);
                        break;
                    case "XAxisId":
                        result.SetAttribute("XAxisKey", value);
                        break;
                    case "YAxisId":
                        result.SetAttribute("YAxisKey", value);
                        break;
                    case "StrokeThickness":
                        result.SetAttribute("StrokeThickness", value);
                        break;
                    case "IsVisible":
                    case "Visibility":
                        result.SetAttribute("IsVisible", string.Equals(value, "Visible", StringComparison.OrdinalIgnoreCase) || string.Equals(value, "True", StringComparison.OrdinalIgnoreCase) ? "True" : "False");
                        break;
                    // x:Name, IsDigitalLine, IsAntialiased etc. have no OxyPlot
                    // equivalent -> dropped. Note: VBChartPlotter.CreateOrGetLine matches
                    // existing lines via YAxisKey, so the name is not required.
                }
            }

            return result;
        }

        /// <summary>
        /// Renames an element (local name and/or namespace) while preserving its
        /// attributes and children.
        /// </summary>
        private static XmlElement RenameElement(XmlDocument doc, XmlElement element, string prefix, string localName, string namespaceUri)
        {
            if (string.Equals(element.LocalName, localName, StringComparison.Ordinal) &&
                string.Equals(element.NamespaceURI, namespaceUri, StringComparison.Ordinal))
                return element;

            var newElement = doc.CreateElement(prefix, localName, namespaceUri);
            foreach (var attr in element.Attributes.OfType<XmlAttribute>().ToList())
            {
                // Skip the old namespace declaration of the previous prefix.
                if (attr is XmlAttribute && attr.Name == "xmlns" && string.IsNullOrEmpty(attr.Prefix) && element.Prefix != string.Empty)
                    continue;
                newElement.Attributes.Append((XmlAttribute)attr.Clone());
            }
            while (element.HasChildNodes)
                newElement.AppendChild(element.FirstChild);

            element.ParentNode?.ReplaceChild(newElement, element);
            return newElement;
        }

        /// <summary>
        /// Ensures that the root element declares the given namespace with a free prefix
        /// and returns the prefix used.
        /// </summary>
        private static string EnsureNamespaceDeclaration(XmlDocument doc, string namespaceUri, string preferredPrefix)
        {
            var root = doc.DocumentElement;
            if (root == null)
                return preferredPrefix;

            foreach (var attr in root.Attributes.OfType<XmlAttribute>())
            {
                if (attr.Name.StartsWith("xmlns:", StringComparison.Ordinal) && attr.Value == namespaceUri)
                    return attr.LocalName;
            }

            string prefix = preferredPrefix;
            int suffix = 1;
            while (root.HasAttribute("xmlns:" + prefix))
                prefix = preferredPrefix + suffix++;

            root.SetAttribute("xmlns:" + prefix, namespaceUri);
            return prefix;
        }

        /// <summary>
        /// Cached result of the runtime check whether the loaded Xaml.Behaviors assembly
        /// supports the RevertOnFalse property of DataTriggerBehavior (shipped with newer
        /// package versions). Mirrors the TriggerRevertCompatibilityMode.Auto behavior of
        /// the designer: only emit the attribute when the property actually exists, so
        /// layouts stay loadable with older package versions.
        /// </summary>
        private static bool? _BehaviorsSupportRevertOnFalse;

        private static bool BehaviorsSupportRevertOnFalse
        {
            get
            {
                if (_BehaviorsSupportRevertOnFalse.HasValue)
                    return _BehaviorsSupportRevertOnFalse.Value;

                bool supported = false;
                try
                {
                    // Fork builds merge all behaviors into Xaml.Behaviors.dll, NuGet packages
                    // ship core behaviors in Xaml.Behaviors.Interactions.dll.
                    string[] candidateAssemblies = new[] { "Xaml.Behaviors", "Xaml.Behaviors.Interactions" };
                    foreach (string assemblyName in candidateAssemblies)
                    {
                        System.Reflection.Assembly assembly = AppDomain.CurrentDomain.GetAssemblies()
                            .FirstOrDefault(a => string.Equals(a.GetName().Name, assemblyName, StringComparison.OrdinalIgnoreCase));
                        if (assembly == null)
                        {
                            try
                            {
                                assembly = System.Reflection.Assembly.Load(new System.Reflection.AssemblyName(assemblyName));
                            }
                            catch
                            {
                                try
                                {
                                    string dllPath = System.IO.Path.Combine(AppContext.BaseDirectory, assemblyName + ".dll");
                                    if (System.IO.File.Exists(dllPath))
                                        assembly = System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyPath(dllPath);
                                }
                                catch
                                {
                                    continue;
                                }
                            }
                        }
                        var dataTriggerType = assembly?.GetType("Avalonia.Xaml.Interactions.Core.DataTriggerBehavior", false);
                        var revertProperty = dataTriggerType?.GetProperty("RevertOnFalse");
                        if (revertProperty != null && revertProperty.PropertyType == typeof(bool))
                        {
                            supported = true;
                            break;
                        }
                    }
                }
                catch
                {
                    supported = false;
                }
                _BehaviorsSupportRevertOnFalse = supported;
                return supported;
            }
        }

        /// <summary>
        /// Adds RevertOnFalse="True" to every DataTriggerBehavior / MultiDataTriggerBehavior
        /// element that does not specify it explicitly. WPF triggers revert their setters
        /// when the condition becomes false - without RevertOnFalse the converted
        /// ChangePropertyActions would never be undone. Behaviors written with an explicit
        /// RevertOnFalse="False" are left untouched.
        /// </summary>
        private static string ForceRevertOnFalseOnBehaviors(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;
            if (!BehaviorsSupportRevertOnFalse)
                return xaml;
            if (xaml.IndexOf("DataTriggerBehavior", StringComparison.OrdinalIgnoreCase) < 0)
                return xaml;

            try
            {
                var doc = new XmlDocument { PreserveWhitespace = true };
                doc.LoadXml(xaml);

                var behaviors = doc.SelectNodes(
                    "//*[local-name() = 'DataTriggerBehavior' or local-name() = 'MultiDataTriggerBehavior']");
                if (behaviors == null)
                    return xaml;

                bool changed = false;
                foreach (var behavior in behaviors.OfType<XmlElement>())
                {
                    if (behavior.HasAttribute("RevertOnFalse"))
                        continue;
                    behavior.SetAttribute("RevertOnFalse", "True");
                    changed = true;
                }

                return changed ? doc.OuterXml : xaml;
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        private static string ConvertControlThemeTriggersToBehaviors(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                if (doc.DocumentElement == null)
                    return xaml;

                string xamlNs = GetDefaultXamlNamespace(doc);
                if (string.IsNullOrEmpty(xamlNs))
                    return xaml;

                // Search for property elements that hold a Style/ControlTheme value.
                // Matches:
                //   - Names containing '.Style' (e.g. ListBox.ItemContainerStyle)
                //   - Names ending with 'Style' (e.g. GraphEdgeStyle)
                //   - Names ending with 'Theme' (e.g. ItemContainerTheme)
                // XPath 1.0 has no ends-with(), so we use substring(length-N) for suffix checks.
                var stylePropertyNodes = doc.SelectNodes(
                    "//*[contains(local-name(), '.Style') " +
                    "or substring(local-name(), string-length(local-name()) - 4) = 'Style' " +
                    "or substring(local-name(), string-length(local-name()) - 4) = 'Theme']");

                // Standalone ControlTheme elements directly inside *.Resources (WPF implicit styles):
                // <Style TargetType="..." BasedOn="..."><Style.Triggers>...</Style.Triggers></Style>
                // becomes <ControlTheme x:Key="{x:Type ...}"> with triggers converted to behaviors.
                // These are not nested in a *.Style/*Theme property element, so the loop below
                // never sees them. ControlTheme has no Triggers property in Avalonia, so the
                // leftover ControlTheme.Triggers element would fail to parse.
                // NOTE: must run before the early return below - a document can contain only
                // resource-level ControlThemes and no *.Style/*Theme property elements.
                ConvertResourceControlThemeTriggers(doc, xamlNs);

                if (stylePropertyNodes == null || stylePropertyNodes.Count == 0)
                    return xaml;

                var styleProperties = stylePropertyNodes
                    .OfType<XmlNode>()
                    .OfType<XmlElement>()
                    .ToList();

                foreach (var styleProperty in styleProperties)
                {
                    if (!styleProperty.LocalName.EndsWith(".Style", StringComparison.OrdinalIgnoreCase) &&
                        !styleProperty.LocalName.EndsWith("Style", StringComparison.OrdinalIgnoreCase) &&
                        !styleProperty.LocalName.EndsWith("Theme", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var ownerElement = styleProperty.ParentNode as XmlElement;
                    if (ownerElement == null)
                        continue;

                    // Accept both WPF (Style) and Avalonia (ControlTheme) names,
                    // since find-and-replace converts `<Style ` but NOT `<Style.Triggers>`
                    // (the dot prevents the space-pattern match).
                    var controlTheme = styleProperty
                        .ChildNodes
                        .OfType<XmlElement>()
                        .FirstOrDefault(e => string.Equals(e.LocalName, "ControlTheme", StringComparison.OrdinalIgnoreCase) ||
                                              string.Equals(e.LocalName, "Style", StringComparison.OrdinalIgnoreCase));

                    if (controlTheme == null)
                        continue;

                    var triggersElement = controlTheme
                        .ChildNodes
                        .OfType<XmlElement>()
                        .FirstOrDefault(e => string.Equals(e.LocalName, "ControlTheme.Triggers", StringComparison.OrdinalIgnoreCase) ||
                                              string.Equals(e.LocalName, "Style.Triggers", StringComparison.OrdinalIgnoreCase));

                    // Copy default setter values from ControlTheme root and optional ControlTheme.Setters block.
                    // A direct Owner.Style/Owner.Theme property always styles its owner, including
                    // when TargetType names a compatible base type. For properties such as
                    // GraphEdgeStyle, which target another object type, keep setters in the theme.
                    bool isDirectOwnerStyle = IsDirectOwnerStyleProperty(ownerElement, styleProperty);
                    if (isDirectOwnerStyle)
                    {
                        foreach (var keyAttribute in controlTheme.Attributes
                            .OfType<XmlAttribute>()
                            .Where(a => string.Equals(a.LocalName, "Key", StringComparison.OrdinalIgnoreCase))
                            .ToList())
                        {
                            controlTheme.RemoveAttributeNode(keyAttribute);
                        }
                    }

                    var targetTypeAttr = controlTheme.GetAttribute("TargetType");
                    bool targetsOwner = isDirectOwnerStyle ||
                                        string.IsNullOrEmpty(targetTypeAttr) ||
                                        OwnerMatchesTargetType(ownerElement, targetTypeAttr);

                    var defaultSetters = new List<XmlElement>();
                    defaultSetters.AddRange(controlTheme
                        .ChildNodes
                        .OfType<XmlElement>()
                        .Where(e => string.Equals(e.LocalName, "Setter", StringComparison.OrdinalIgnoreCase)));

                    var settersContainer = controlTheme
                        .ChildNodes
                        .OfType<XmlElement>()
                        .FirstOrDefault(e => string.Equals(e.LocalName, "ControlTheme.Setters", StringComparison.OrdinalIgnoreCase) ||
                                              string.Equals(e.LocalName, "Style.Setters", StringComparison.OrdinalIgnoreCase));

                    if (settersContainer != null)
                    {
                        defaultSetters.AddRange(settersContainer
                            .ChildNodes
                            .OfType<XmlElement>()
                            .Where(e => string.Equals(e.LocalName, "Setter", StringComparison.OrdinalIgnoreCase)));
                    }

                    int movedDefaultSetterCount = 0;
                    if (targetsOwner)
                    {
                        foreach (var setter in defaultSetters)
                        {
                            var propertyName = setter.GetAttribute("Property");
                            var propertyValue = setter.GetAttribute("Value");
                            if (string.IsNullOrWhiteSpace(propertyName))
                                continue;

                            // Only convert plain properties to owner attributes.
                            if (propertyName.Contains(".") || propertyName.Contains(":"))
                                continue;

                            propertyName = NormalizeTriggerPropertyName(propertyName);

                            // Complex setter values (<Setter.Value> element, e.g. a
                            // LinearGradientBrush) cannot be written as an attribute - move
                            // them to the owner as a dotted property element instead, otherwise
                            // the property would be set to an empty string.
                            var setterValueElement = setter
                                .ChildNodes
                                .OfType<XmlElement>()
                                .FirstOrDefault(e => string.Equals(e.LocalName, "Setter.Value", StringComparison.OrdinalIgnoreCase) ||
                                                      string.Equals(e.LocalName, "ControlTheme.Value", StringComparison.OrdinalIgnoreCase));
                            var complexValue = setterValueElement?
                                .ChildNodes
                                .OfType<XmlElement>()
                                .FirstOrDefault();

                            if (complexValue != null)
                            {
                                var propertyElement = ownerElement.OwnerDocument.CreateElement(
                                    ownerElement.Prefix, ownerElement.LocalName + "." + propertyName, ownerElement.NamespaceURI);
                                propertyElement.AppendChild(complexValue);
                                ownerElement.AppendChild(propertyElement);

                                setter.ParentNode?.RemoveChild(setter);
                                movedDefaultSetterCount++;
                                continue;
                            }

                            if (string.IsNullOrWhiteSpace(propertyValue))
                                continue;

                            propertyValue = NormalizeTriggerPropertyValue(propertyName, propertyValue);

                            if (!ownerElement.HasAttribute(propertyName))
                            {
                                ownerElement.SetAttribute(propertyName, propertyValue);
                                setter.ParentNode?.RemoveChild(setter);
                                movedDefaultSetterCount++;
                            }
                        }

                        if (settersContainer != null && !settersContainer.ChildNodes.OfType<XmlElement>().Any())
                            controlTheme.RemoveChild(settersContainer);
                    }

                    if (triggersElement == null)
                    {
                        // Clean up redundant style wrappers:
                        // 1) setters were successfully moved to owner attributes, or
                        // 2) style has no default setters at all.
                        if (movedDefaultSetterCount > 0 || defaultSetters.Count == 0)
                        {
                            ownerElement.RemoveChild(styleProperty);
                        }

                        continue;
                    }

                    var interactionBehaviors = doc.CreateElement("Interaction.Behaviors", xamlNs);
                    bool hasBehavior = false;

                    foreach (var dataTrigger in triggersElement
                        .ChildNodes
                        .OfType<XmlElement>()
                        .Where(e => string.Equals(e.LocalName, "DataTrigger", StringComparison.OrdinalIgnoreCase)))
                    {
                        var behavior = doc.CreateElement("DataTriggerBehavior", xamlNs);

                        foreach (var attr in dataTrigger.Attributes.OfType<XmlAttribute>())
                        {
                            // Collapse embedded whitespace (newlines, tabs, multiple spaces) into single spaces
                            // so OuterXml does not emit &#xA; entities for multi-line attribute values.
                            string value = attr.Value;
                            if (value.IndexOf('\n') >= 0 || value.IndexOf('\r') >= 0 || value.IndexOf('\t') >= 0)
                            {
                                value = string.Join(" ", value
                                    .Split(new[] { '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                                    .Select(v => v.Trim()));
                            }
                            behavior.SetAttribute(attr.Name, value);
                        }

                        int actionCount = 0;
                        foreach (var setter in dataTrigger
                            .ChildNodes
                            .OfType<XmlElement>()
                            .Where(e => string.Equals(e.LocalName, "Setter", StringComparison.OrdinalIgnoreCase)))
                        {
                            var propertyName = setter.GetAttribute("Property");
                            if (string.IsNullOrWhiteSpace(propertyName))
                                continue;

                            // ChangePropertyAction supports attached properties via dotted names
                            // (e.g. "Grid.Column") - PropertyHelper.FindAvaloniaAttachedProperty
                            // resolves them through AvaloniaPropertyRegistry. Only namespace-
                            // prefixed names ("vb:...") cannot be resolved.
                            if (propertyName.Contains(":"))
                                continue;

                            propertyName = NormalizeTriggerPropertyName(propertyName);
                            var propertyValue = NormalizeTriggerPropertyValue(propertyName, setter.GetAttribute("Value"));

                            var action = doc.CreateElement("ChangePropertyAction", xamlNs);
                            action.SetAttribute("PropertyName", propertyName);
                            action.SetAttribute("Value", propertyValue);
                            behavior.AppendChild(action);
                            actionCount++;
                        }

                        var enterActions = dataTrigger
                            .ChildNodes
                            .OfType<XmlElement>()
                            .FirstOrDefault(e => string.Equals(e.LocalName, "DataTrigger.EnterActions", StringComparison.OrdinalIgnoreCase));

                        actionCount += AppendBeginStoryboardAnimations(doc, xamlNs, ownerElement, behavior, enterActions, null);

                        if (actionCount > 0)
                        {
                            interactionBehaviors.AppendChild(behavior);
                            hasBehavior = true;
                        }
                    }

                    foreach (var trigger in triggersElement
                        .ChildNodes
                        .OfType<XmlElement>()
                        .Where(e => string.Equals(e.LocalName, "Trigger", StringComparison.OrdinalIgnoreCase)))
                    {
                        var triggerProperty = trigger.GetAttribute("Property");
                        if (string.IsNullOrWhiteSpace(triggerProperty))
                            continue;

                        // Keep Trigger conversion aligned with ChangePropertyAction constraints.
                        if (triggerProperty.Contains(".") || triggerProperty.Contains(":"))
                            continue;

                        triggerProperty = NormalizeTriggerPropertyName(triggerProperty);
                        string triggerValue = NormalizeTriggerPropertyValue(triggerProperty, trigger.GetAttribute("Value"));

                        var behavior = doc.CreateElement("DataTriggerBehavior", xamlNs);
                        behavior.SetAttribute("Value", triggerValue);

                        var behaviorBindingProperty = doc.CreateElement("DataTriggerBehavior.Binding", xamlNs);
                        var behaviorBinding = doc.CreateElement("Binding", xamlNs);
                        behaviorBinding.SetAttribute("Path", triggerProperty);
                        behaviorBinding.SetAttribute("RelativeSource", "{RelativeSource Self}");
                        behaviorBindingProperty.AppendChild(behaviorBinding);
                        behavior.AppendChild(behaviorBindingProperty);

                        int actionCount = 0;
                        foreach (var setter in trigger
                            .ChildNodes
                            .OfType<XmlElement>()
                            .Where(e => string.Equals(e.LocalName, "Setter", StringComparison.OrdinalIgnoreCase)))
                        {
                            var propertyName = setter.GetAttribute("Property");
                            if (string.IsNullOrWhiteSpace(propertyName))
                                continue;

                            // ChangePropertyAction supports attached properties via dotted names.
                            if (propertyName.Contains(":"))
                                continue;

                            propertyName = NormalizeTriggerPropertyName(propertyName);
                            var propertyValue = NormalizeTriggerPropertyValue(propertyName, setter.GetAttribute("Value"));

                            var action = doc.CreateElement("ChangePropertyAction", xamlNs);
                            action.SetAttribute("PropertyName", propertyName);
                            action.SetAttribute("Value", propertyValue);
                            behavior.AppendChild(action);
                            actionCount++;
                        }

                        var enterActions = trigger
                            .ChildNodes
                            .OfType<XmlElement>()
                            .FirstOrDefault(e => string.Equals(e.LocalName, "Trigger.EnterActions", StringComparison.OrdinalIgnoreCase));

                        var stopStoryboardFallbackValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        actionCount += AppendBeginStoryboardAnimations(doc, xamlNs, ownerElement, behavior, enterActions, stopStoryboardFallbackValues);

                        if (actionCount > 0)
                        {
                            interactionBehaviors.AppendChild(behavior);
                            hasBehavior = true;
                        }

                        var exitActions = trigger
                            .ChildNodes
                            .OfType<XmlElement>()
                            .FirstOrDefault(e => string.Equals(e.LocalName, "Trigger.ExitActions", StringComparison.OrdinalIgnoreCase));

                        bool hasStopStoryboard = exitActions != null && exitActions
                            .ChildNodes
                            .OfType<XmlElement>()
                            .Any(e => string.Equals(e.LocalName, "StopStoryboard", StringComparison.OrdinalIgnoreCase));

                        string inverseValue = TryInvertBooleanLiteral(triggerValue);
                        if (hasStopStoryboard && !string.IsNullOrWhiteSpace(inverseValue) && stopStoryboardFallbackValues.Count > 0)
                        {
                            var stopBehavior = doc.CreateElement("DataTriggerBehavior", xamlNs);
                            stopBehavior.SetAttribute("Value", inverseValue);

                            var stopBehaviorBindingProperty = doc.CreateElement("DataTriggerBehavior.Binding", xamlNs);
                            var stopBehaviorBinding = doc.CreateElement("Binding", xamlNs);
                            stopBehaviorBinding.SetAttribute("Path", triggerProperty);
                            stopBehaviorBinding.SetAttribute("RelativeSource", "{RelativeSource Self}");
                            stopBehaviorBindingProperty.AppendChild(stopBehaviorBinding);
                            stopBehavior.AppendChild(stopBehaviorBindingProperty);

                            int stopActionCount = 0;
                            foreach (var kvp in stopStoryboardFallbackValues)
                            {
                                var stopAction = doc.CreateElement("ChangePropertyAction", xamlNs);
                                stopAction.SetAttribute("PropertyName", kvp.Key);
                                stopAction.SetAttribute("Value", kvp.Value);
                                stopBehavior.AppendChild(stopAction);
                                stopActionCount++;
                            }

                            if (stopActionCount > 0)
                            {
                                interactionBehaviors.AppendChild(stopBehavior);
                                hasBehavior = true;
                            }
                        }
                    }

                    foreach (var multiDataTrigger in triggersElement
                        .ChildNodes
                        .OfType<XmlElement>()
                        .Where(e => string.Equals(e.LocalName, "MultiDataTrigger", StringComparison.OrdinalIgnoreCase)))
                    {
                        var conditionsElement = multiDataTrigger
                            .ChildNodes
                            .OfType<XmlElement>()
                            .FirstOrDefault(e => string.Equals(e.LocalName, "MultiDataTrigger.Conditions", StringComparison.OrdinalIgnoreCase));

                        if (conditionsElement == null)
                            continue;

                        var conditionElements = conditionsElement
                            .ChildNodes
                            .OfType<XmlElement>()
                            .Where(e => string.Equals(e.LocalName, "Condition", StringComparison.OrdinalIgnoreCase))
                            .ToList();

                        if (conditionElements.Count == 0)
                            continue;

                        var behavior = doc.CreateElement("DataTriggerBehavior", xamlNs);
                        behavior.SetAttribute("Value", "True");

                        var behaviorBindingProperty = doc.CreateElement("DataTriggerBehavior.Binding", xamlNs);
                        var multiBinding = doc.CreateElement("MultiBinding", xamlNs);

                        bool allConditionsConverted = true;
                        var expectedValues = new List<string>();
                        foreach (var condition in conditionElements)
                        {
                            var conditionBinding = condition.GetAttribute("Binding");
                            if (string.IsNullOrWhiteSpace(conditionBinding))
                            {
                                allConditionsConverted = false;
                                break;
                            }

                            var bindingElement = CreateBindingElementFromMarkup(doc, xamlNs, conditionBinding);
                            if (bindingElement == null)
                            {
                                allConditionsConverted = false;
                                break;
                            }

                            // The expected value of each condition is collected and evaluated
                            // centrally by ConverterMultiDataTrigger on the MultiBinding level.
                            // This keeps the original condition converters intact (e.g.
                            // {StaticResource TimelineStatusConverter}) and supports both
                            // boolean checks and value comparisons (via ObjectEqualsConverter).
                            expectedValues.Add(condition.GetAttribute("Value"));

                            multiBinding.AppendChild(bindingElement);
                        }

                        if (!allConditionsConverted)
                            continue;

                        multiBinding.SetAttribute("Converter", "{x:Static vb:ConverterMultiDataTrigger.Current}");
                        multiBinding.SetAttribute("ConverterParameter", string.Join(",", expectedValues));

                        behaviorBindingProperty.AppendChild(multiBinding);
                        behavior.AppendChild(behaviorBindingProperty);

                        // Collect setters from both direct children AND nested .Setters container.
                        // WPF XAML can use either <MultiDataTrigger><Setter .../></MultiDataTrigger>
                        // or <MultiDataTrigger><MultiDataTrigger.Setters><Setter .../></MultiDataTrigger.Setters></MultiDataTrigger>.
                        var settersFromDirectChildren = multiDataTrigger
                            .ChildNodes
                            .OfType<XmlElement>()
                            .Where(e => string.Equals(e.LocalName, "Setter", StringComparison.OrdinalIgnoreCase))
                            .ToList();

                        var mdtSettersContainer = multiDataTrigger
                            .ChildNodes
                            .OfType<XmlElement>()
                            .FirstOrDefault(e => string.Equals(e.LocalName, "MultiDataTrigger.Setters", StringComparison.OrdinalIgnoreCase));

                        if (mdtSettersContainer != null)
                        {
                            var settersFromContainer = mdtSettersContainer
                                .ChildNodes
                                .OfType<XmlElement>()
                                .Where(e => string.Equals(e.LocalName, "Setter", StringComparison.OrdinalIgnoreCase))
                                .ToList();
                            settersFromDirectChildren.AddRange(settersFromContainer);
                        }

                        foreach (var setter in settersFromDirectChildren)
                        {
                            var propertyName = setter.GetAttribute("Property");
                            if (string.IsNullOrWhiteSpace(propertyName))
                                continue;

                            // ChangePropertyAction supports attached properties via dotted names.
                            if (propertyName.Contains(":"))
                                continue;

                            propertyName = NormalizeTriggerPropertyName(propertyName);
                            var propertyValue = NormalizeTriggerPropertyValue(propertyName, setter.GetAttribute("Value"));

                            var action = doc.CreateElement("ChangePropertyAction", xamlNs);
                            action.SetAttribute("PropertyName", propertyName);
                            action.SetAttribute("Value", propertyValue);
                            behavior.AppendChild(action);
                        }

                        interactionBehaviors.AppendChild(behavior);
                        hasBehavior = true;
                    }

                    if (!hasBehavior)
                        continue;

                    if (targetsOwner)
                    {
                        // The style targets the owner element itself (e.g. TextBlock.Style with
                        // TargetType=VBTextBlock on a VBTextBlock). Behaviors must be attached to
                        // the actual control (the owner), NOT to the ControlTheme: behaviors inside
                        // a ControlTheme bind to the ControlTheme object, which is not an
                        // AvaloniaObject control and has no styled properties like Foreground -
                        // ChangePropertyAction would throw
                        // "Cannot find a property named X on type ControlTheme" at runtime.
                        ownerElement.AppendChild(interactionBehaviors);

                        // Remove the triggers element (already converted). Keep the ControlTheme
                        // when it still carries meaningful content such as a BasedOn reference.
                        controlTheme.RemoveChild(triggersElement);

                        if (IsRedundantOwnerControlTheme(controlTheme))
                            ownerElement.RemoveChild(styleProperty);
                    }
                    else
                    {
                        // The property style targets objects other than its owner (e.g.
                        // ListBox.ItemContainerStyle). Interaction.Behaviors cannot be attached
                        // to a ControlTheme because ChangePropertyAction would then target the
                        // ControlTheme instance rather than an item it styles. Keep the valid
                        // theme and discard only the unsupported trigger conversion.
                        controlTheme.RemoveChild(triggersElement);
                    }
                }

                // Standalone ControlTheme elements directly inside *.Resources (WPF implicit styles):
                // <Style TargetType="..." BasedOn="..."><Style.Triggers>...</Style.Triggers></Style>
                // becomes <ControlTheme x:Key="{x:Type ...}"> with triggers converted to behaviors.
                // These are not nested in a *.Style/*Theme property element, so the loop above
                // never sees them. ControlTheme has no Triggers property in Avalonia, so the
                // leftover ControlTheme.Triggers element would fail to parse.
                ConvertResourceControlThemeTriggers(doc, xamlNs);

                return doc.OuterXml;
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        /// <summary>
        /// Converts WPF ControlTemplate.Triggers blocks into Avalonia nested styles.
        /// Avalonia's ControlTemplate has no Triggers property; conditional setters are
        /// expressed as nested styles using pseudo-class selectors, e.g.
        /// <code>
        /// &lt;Trigger Property="IsChecked" Value="True"&gt;
        ///   &lt;Setter TargetName="CheckMark" Property="Visibility" Value="Visible"/&gt;
        /// &lt;/Trigger&gt;
        /// </code>
        /// becomes
        /// <code>
        /// &lt;Style Selector="^:checked /template/ #CheckMark"&gt;
        ///   &lt;Setter Property="IsVisible" Value="True"/&gt;
        /// &lt;/Style&gt;
        /// </code>
        /// Triggers whose condition cannot be mapped to an Avalonia pseudo-class are dropped.
        /// </summary>
        private static string ConvertControlTemplateTriggers(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml) || !xaml.Contains("ControlTemplate", StringComparison.OrdinalIgnoreCase))
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                if (doc.DocumentElement == null)
                    return xaml;

                string xamlNs = GetDefaultXamlNamespace(doc);
                if (string.IsNullOrEmpty(xamlNs))
                    return xaml;

                var templates = doc.SelectNodes("//*[local-name()='ControlTemplate']");
                if (templates == null)
                    return xaml;

                foreach (var template in templates.OfType<XmlElement>())
                {
                    var triggersElement = template
                        .ChildNodes
                        .OfType<XmlElement>()
                        .FirstOrDefault(e => string.Equals(e.LocalName, "ControlTemplate.Triggers", StringComparison.OrdinalIgnoreCase) ||
                                              string.Equals(e.LocalName, "Template.Triggers", StringComparison.OrdinalIgnoreCase));

                    if (triggersElement == null)
                        continue;

                    foreach (var trigger in triggersElement
                        .ChildNodes
                        .OfType<XmlElement>()
                        .Where(e => string.Equals(e.LocalName, "Trigger", StringComparison.OrdinalIgnoreCase)))
                    {
                        var triggerProperty = trigger.GetAttribute("Property");
                        var triggerValue = trigger.GetAttribute("Value");
                        if (string.IsNullOrWhiteSpace(triggerProperty))
                            continue;

                        string pseudoClass = MapTriggerPropertyToPseudoClass(triggerProperty, triggerValue);
                        if (pseudoClass == null)
                            continue;

                        string selector = "^" + pseudoClass;

                        // SourceName redirects the trigger condition to a named element
                        // within the template instead of the templated parent.
                        var sourceName = trigger.GetAttribute("SourceName");
                        if (!string.IsNullOrWhiteSpace(sourceName))
                            selector = "^ #" + sourceName + pseudoClass;

                        var style = doc.CreateElement("Style", xamlNs);

                        var setters = trigger
                            .ChildNodes
                            .OfType<XmlElement>()
                            .Where(e => string.Equals(e.LocalName, "Setter", StringComparison.OrdinalIgnoreCase))
                            .ToList();

                        foreach (var setter in setters)
                        {
                            var propertyName = setter.GetAttribute("Property");
                            if (string.IsNullOrWhiteSpace(propertyName))
                                continue;

                            propertyName = NormalizeTriggerPropertyName(propertyName);
                            var propertyValue = NormalizeTriggerPropertyValue(propertyName, setter.GetAttribute("Value"));

                            var styleSetter = doc.CreateElement("Setter", xamlNs);
                            styleSetter.SetAttribute("Property", propertyName);
                            styleSetter.SetAttribute("Value", propertyValue);
                            style.AppendChild(styleSetter);

                            var targetName = setter.GetAttribute("TargetName");
                            if (!string.IsNullOrWhiteSpace(targetName) && !selector.Contains("/template/"))
                            {
                                // Avalonia selectors require an element type: "/template/ Rectangle#Name".
                                var namedElement = template.SelectSingleNode(
                                    $"//*[@*[local-name()='Name']='{targetName}']");
                                string elementType = (namedElement as XmlElement)?.LocalName;
                                selector += " /template/ " +
                                            (string.IsNullOrEmpty(elementType) ? "" : elementType + "#") + targetName;
                            }
                        }

                        if (style.ChildNodes.Count == 0)
                            continue;

                        style.SetAttribute("Selector", selector);
                        InsertControlTemplateTriggerStyle(template, style);
                    }

                    template.RemoveChild(triggersElement);
                }

                return doc.OuterXml;
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        /// <summary>
        /// Inserts a converted trigger style into the ControlTheme that owns the given
        /// ControlTemplate (as sibling of the Template setter), matching the Avalonia
        /// theme pattern. Falls back to nesting the style inside the template's root
        /// element when no owning ControlTheme exists.
        /// </summary>
        private static void InsertControlTemplateTriggerStyle(XmlElement template, XmlElement style)
        {
            // ControlTemplate -> Setter.Value -> Setter -> ControlTheme
            var setterValue = template.ParentNode as XmlElement;
            var setter = setterValue?.LocalName == "Setter.Value" ? setterValue.ParentNode as XmlElement : null;
            var controlTheme = setter?.LocalName == "Setter" ? setter.ParentNode as XmlElement : null;

            if (controlTheme != null &&
                string.Equals(controlTheme.LocalName, "ControlTheme", StringComparison.OrdinalIgnoreCase))
            {
                controlTheme.AppendChild(style);
                return;
            }

            var rootVisual = template
                .ChildNodes
                .OfType<XmlElement>()
                .FirstOrDefault(e => !e.LocalName.Contains('.'));
            rootVisual?.AppendChild(style);
        }

        /// <summary>
        /// Maps a WPF trigger property/value pair to an Avalonia pseudo-class selector
        /// fragment (including the leading ':'), or null when no equivalent exists.
        /// </summary>
        private static string MapTriggerPropertyToPseudoClass(string propertyName, string propertyValue)
        {
            bool isTrue = IsTrueLiteral(propertyValue);

            if (string.Equals(propertyName, "IsChecked", StringComparison.OrdinalIgnoreCase))
                return isTrue ? ":checked" : ":unchecked";

            if (string.Equals(propertyName, "IsEnabled", StringComparison.OrdinalIgnoreCase))
                return isTrue ? ":enabled" : ":disabled";

            if (!isTrue)
                return null;

            if (string.Equals(propertyName, "IsMouseOver", StringComparison.OrdinalIgnoreCase))
                return ":pointerover";

            if (string.Equals(propertyName, "IsPressed", StringComparison.OrdinalIgnoreCase))
                return ":pressed";

            if (string.Equals(propertyName, "IsFocused", StringComparison.OrdinalIgnoreCase))
                return ":focus";

            if (string.Equals(propertyName, "IsKeyboardFocusWithin", StringComparison.OrdinalIgnoreCase))
                return ":focus-within";

            return null;
        }

        /// <summary>
        /// Converts ControlTheme.Triggers blocks of standalone ControlTheme elements located
        /// directly inside *.Resources property elements into Interaction.Behaviors.
        /// </summary>
        private static void ConvertResourceControlThemeTriggers(XmlDocument doc, string xamlNs)
        {
            // IMPORTANT: use local-name() for the child test. An unprefixed XPath name test
            // like "/ControlTheme" only matches elements with a NULL namespace URI, but the
            // ControlTheme elements inherit the default xmlns (avaloniaui) and would never match.
            var resourceControlThemes = doc.SelectNodes(
                "//*[contains(local-name(), '.Resources')]//*[local-name() = 'ControlTheme']");
            if (resourceControlThemes == null)
                return;

            foreach (var controlTheme in resourceControlThemes.OfType<XmlNode>().OfType<XmlElement>().ToList())
            {
                var triggersElement = controlTheme
                    .ChildNodes
                    .OfType<XmlElement>()
                    .FirstOrDefault(e => string.Equals(e.LocalName, "ControlTheme.Triggers", StringComparison.OrdinalIgnoreCase) ||
                                          string.Equals(e.LocalName, "Style.Triggers", StringComparison.OrdinalIgnoreCase));

                if (triggersElement == null)
                    continue;

                var interactionBehaviors = doc.CreateElement("Interaction.Behaviors", xamlNs);
                bool hasBehavior = false;

                foreach (var dataTrigger in triggersElement
                    .ChildNodes
                    .OfType<XmlElement>()
                    .Where(e => string.Equals(e.LocalName, "DataTrigger", StringComparison.OrdinalIgnoreCase)))
                {
                    var behavior = doc.CreateElement("DataTriggerBehavior", xamlNs);

                    foreach (var attr in dataTrigger.Attributes.OfType<XmlAttribute>())
                    {
                        // Collapse embedded whitespace (newlines, tabs, multiple spaces) into single spaces
                        // so OuterXml does not emit &#xA; entities for multi-line attribute values.
                        string value = attr.Value;
                        if (value.IndexOf('\n') >= 0 || value.IndexOf('\r') >= 0 || value.IndexOf('\t') >= 0)
                        {
                            value = string.Join(" ", value
                                .Split(new[] { '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                                .Select(v => v.Trim()));
                        }
                        behavior.SetAttribute(attr.Name, value);
                    }

                    int actionCount = 0;
                    foreach (var setter in dataTrigger
                        .ChildNodes
                        .OfType<XmlElement>()
                        .Where(e => string.Equals(e.LocalName, "Setter", StringComparison.OrdinalIgnoreCase)))
                    {
                        var propertyName = setter.GetAttribute("Property");
                        if (string.IsNullOrWhiteSpace(propertyName))
                            continue;

                        // ChangePropertyAction expects simple target property names.
                        if (propertyName.Contains(".") || propertyName.Contains(":"))
                            continue;

                        propertyName = NormalizeTriggerPropertyName(propertyName);
                        var propertyValue = NormalizeTriggerPropertyValue(propertyName, setter.GetAttribute("Value"));

                        var action = doc.CreateElement("ChangePropertyAction", xamlNs);
                        action.SetAttribute("PropertyName", propertyName);
                        action.SetAttribute("Value", propertyValue);
                        behavior.AppendChild(action);
                        actionCount++;
                    }

                    if (actionCount > 0)
                    {
                        interactionBehaviors.AppendChild(behavior);
                        hasBehavior = true;
                    }
                }

                if (hasBehavior)
                {
                    // NOTE: There is no single owner element for resource-level implicit styles -
                    // the ControlTheme applies to every instance of its TargetType. Attaching
                    // behaviors to the ControlTheme itself would make ChangePropertyAction fail at
                    // runtime ("Cannot find a property named X on type ControlTheme"), because the
                    // ControlTheme is not a control and has no styled properties. Therefore the
                    // converted behaviors are NOT emitted here; the triggers are dropped and only
                    // the default setters of the theme remain effective.
                    // (Property-element styles like TextBlock.Style are handled by
                    // ConvertControlThemeTriggersToBehaviors, which attaches behaviors to the
                    // owner element instead.)
                    hasBehavior = false;
                }

                // Remove the triggers element in any case - ControlTheme has no Triggers property.
                controlTheme.RemoveChild(triggersElement);
            }
        }

        private static string NormalizeTriggerPropertyName(string propertyName)
        {
            if (string.IsNullOrWhiteSpace(propertyName))
                return propertyName;

            propertyName = RemoveRegularPropertyNamespaceQualifier(propertyName);

            if (string.Equals(propertyName, "Visibility", StringComparison.OrdinalIgnoreCase))
                return "IsVisible";

            return propertyName;
        }

        /// <summary>
        /// Removes XML namespace qualifiers from regular properties used by styles and
        /// triggers. WPF accepts values such as <c>vb:WidthContent</c>, while Avalonia
        /// resolves regular setter properties against the target type without a prefix.
        /// Dotted attached-property names are intentionally preserved.
        /// </summary>
        private static string NormalizeStylePropertyReferences(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml) || xaml.IndexOf(':') < 0)
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                bool modified = false;
                foreach (XmlElement element in doc.GetElementsByTagName("*").OfType<XmlElement>())
                {
                    string attributeName = null;
                    if (string.Equals(element.LocalName, "Setter", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(element.LocalName, "Trigger", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(element.LocalName, "Condition", StringComparison.OrdinalIgnoreCase))
                    {
                        attributeName = "Property";
                    }
                    else if (string.Equals(element.LocalName, "ChangePropertyAction", StringComparison.OrdinalIgnoreCase))
                    {
                        attributeName = "PropertyName";
                    }

                    if (attributeName == null || !element.HasAttribute(attributeName))
                        continue;

                    string propertyName = element.GetAttribute(attributeName);
                    string normalizedName = RemoveRegularPropertyNamespaceQualifier(propertyName);
                    if (string.Equals(propertyName, normalizedName, StringComparison.Ordinal))
                        continue;

                    element.SetAttribute(attributeName, normalizedName);
                    modified = true;
                }

                return modified ? doc.OuterXml : xaml;
            }
            catch
            {
                return xaml;
            }
        }

        private static string RemoveRegularPropertyNamespaceQualifier(string propertyName)
        {
            if (string.IsNullOrWhiteSpace(propertyName))
                return propertyName;

            int colonIndex = propertyName.IndexOf(':');
            if (colonIndex <= 0 || propertyName.IndexOf('.', colonIndex + 1) >= 0)
                return propertyName;

            return propertyName.Substring(colonIndex + 1);
        }

        private static string ConvertStoryboardTargetProperty(string targetProperty)
        {
            if (string.IsNullOrWhiteSpace(targetProperty))
                return targetProperty;

            string trimmed = targetProperty.Trim();
            if (trimmed.Contains("(") && trimmed.Contains(")"))
            {
                var matches = Regex.Matches(trimmed, @"\(([^)]+)\)");
                if (matches.Count > 0)
                {
                    return matches[matches.Count - 1].Groups[1].Value.Trim();
                }
            }

            return trimmed;
        }

        /// <summary>
        /// Converts a WPF ColorAnimation Storyboard.TargetProperty to the equivalent Avalonia
        /// animation target property. WPF animates the color within a brush, e.g.
        /// "(Fill).(SolidColorBrush.Color)" - Avalonia animates the brush property itself
        /// ("Fill") with color values, so only the first property path segment is kept.
        /// </summary>
        private static string ConvertColorAnimationTargetProperty(string targetProperty)
        {
            if (string.IsNullOrWhiteSpace(targetProperty))
                return targetProperty;

            string trimmed = targetProperty.Trim();
            if (trimmed.Contains("(") && trimmed.Contains(")"))
            {
                var matches = Regex.Matches(trimmed, @"\(([^)]+)\)");
                if (matches.Count > 0)
                {
                    // First segment: "(Fill).(SolidColorBrush.Color)" -> "Fill"
                    string first = matches[0].Groups[1].Value.Trim();
                    // Strip an optional owner-type prefix like "Rectangle.Fill" -> "Fill"
                    int dotIndex = first.IndexOf('.');
                    if (dotIndex >= 0)
                        first = first.Substring(dotIndex + 1);
                    return first;
                }
            }

            return trimmed;
        }

        private static int AppendBeginStoryboardAnimations(
            XmlDocument doc,
            string xamlNs,
            XmlElement ownerElement,
            XmlElement behavior,
            XmlElement actionsContainer,
            Dictionary<string, string> stopStoryboardFallbackValues)
        {
            if (doc == null || ownerElement == null || behavior == null || actionsContainer == null)
                return 0;

            int actionCount = 0;
            foreach (var beginStoryboard in actionsContainer
                .ChildNodes
                .OfType<XmlElement>()
                .Where(e => string.Equals(e.LocalName, "BeginStoryboard", StringComparison.OrdinalIgnoreCase)))
            {
                var storyboard = beginStoryboard
                    .ChildNodes
                    .OfType<XmlElement>()
                    .FirstOrDefault(e => string.Equals(e.LocalName, "Storyboard", StringComparison.OrdinalIgnoreCase));

                if (storyboard == null)
                    continue;

                foreach (var doubleAnimation in storyboard
                    .ChildNodes
                    .OfType<XmlElement>()
                    .Where(e => string.Equals(e.LocalName, "DoubleAnimation", StringComparison.OrdinalIgnoreCase)))
                {
                    string targetProperty = ConvertStoryboardTargetProperty(doubleAnimation.GetAttribute("Storyboard.TargetProperty"));
                    string from = doubleAnimation.GetAttribute("From");
                    string to = doubleAnimation.GetAttribute("To");
                    string duration = doubleAnimation.GetAttribute("Duration");

                    if (string.IsNullOrWhiteSpace(targetProperty)
                        || string.IsNullOrWhiteSpace(from)
                        || string.IsNullOrWhiteSpace(to)
                        || string.IsNullOrWhiteSpace(duration))
                        continue;

                    var beginAnimationAction = doc.CreateElement("BeginAnimationAction", xamlNs);
                    var beginAnimationActionProperty = doc.CreateElement("BeginAnimationAction.Animation", xamlNs);
                    var animation = doc.CreateElement("Animation", xamlNs);
                    animation.SetAttribute("Duration", duration);
                    animation.SetAttribute("IterationCount", ConvertRepeatBehaviorToIterationCount(doubleAnimation.GetAttribute("RepeatBehavior")));
                    animation.SetAttribute("FillMode", "Forward");
                    animation.SetAttribute("SetterTargetType", "http://schemas.microsoft.com/winfx/2006/xaml", GetOwnerSetterTargetTypeName(doc, ownerElement));

                    if (IsExplicitTrueLiteral(doubleAnimation.GetAttribute("AutoReverse")))
                    {
                        animation.SetAttribute("PlaybackDirection", "Alternate");
                    }

                    var keyFrameStart = doc.CreateElement("KeyFrame", xamlNs);
                    keyFrameStart.SetAttribute("Cue", "0%");
                    var keyFrameStartSetter = doc.CreateElement("Setter", xamlNs);
                    keyFrameStartSetter.SetAttribute("Property", targetProperty);
                    keyFrameStartSetter.SetAttribute("Value", from);
                    keyFrameStart.AppendChild(keyFrameStartSetter);

                    var keyFrameEnd = doc.CreateElement("KeyFrame", xamlNs);
                    keyFrameEnd.SetAttribute("Cue", "100%");
                    var keyFrameEndSetter = doc.CreateElement("Setter", xamlNs);
                    keyFrameEndSetter.SetAttribute("Property", targetProperty);
                    keyFrameEndSetter.SetAttribute("Value", to);
                    keyFrameEnd.AppendChild(keyFrameEndSetter);

                    animation.AppendChild(keyFrameStart);
                    animation.AppendChild(keyFrameEnd);
                    beginAnimationActionProperty.AppendChild(animation);
                    beginAnimationAction.AppendChild(beginAnimationActionProperty);
                    behavior.AppendChild(beginAnimationAction);

                    if (stopStoryboardFallbackValues != null)
                    {
                        stopStoryboardFallbackValues[targetProperty] = to;
                    }

                    actionCount++;
                }

                // WPF ColorAnimation, e.g. Storyboard.TargetProperty="(Fill).(SolidColorBrush.Color)".
                // In Avalonia this is expressed as an animation of the brush property itself
                // (e.g. "Fill") with color values in the key frames - Avalonia interpolates
                // brush colors automatically.
                foreach (var colorAnimation in storyboard
                    .ChildNodes
                    .OfType<XmlElement>()
                    .Where(e => string.Equals(e.LocalName, "ColorAnimation", StringComparison.OrdinalIgnoreCase)))
                {
                    string targetProperty = ConvertColorAnimationTargetProperty(colorAnimation.GetAttribute("Storyboard.TargetProperty"));
                    string from = colorAnimation.GetAttribute("From");
                    string to = colorAnimation.GetAttribute("To");
                    string duration = colorAnimation.GetAttribute("Duration");

                    if (string.IsNullOrWhiteSpace(targetProperty)
                        || string.IsNullOrWhiteSpace(to)
                        || string.IsNullOrWhiteSpace(duration))
                        continue;

                    var beginAnimationAction = doc.CreateElement("BeginAnimationAction", xamlNs);
                    var beginAnimationActionProperty = doc.CreateElement("BeginAnimationAction.Animation", xamlNs);
                    var animation = doc.CreateElement("Animation", xamlNs);
                    animation.SetAttribute("Duration", duration);
                    animation.SetAttribute("IterationCount", ConvertRepeatBehaviorToIterationCount(colorAnimation.GetAttribute("RepeatBehavior")));
                    animation.SetAttribute("FillMode", "Forward");
                    animation.SetAttribute("SetterTargetType", "http://schemas.microsoft.com/winfx/2006/xaml", GetOwnerSetterTargetTypeName(doc, ownerElement));

                    if (IsExplicitTrueLiteral(colorAnimation.GetAttribute("AutoReverse")))
                    {
                        animation.SetAttribute("PlaybackDirection", "Alternate");
                    }

                    var keyFrameStart = doc.CreateElement("KeyFrame", xamlNs);
                    keyFrameStart.SetAttribute("Cue", "0%");
                    var keyFrameStartSetter = doc.CreateElement("Setter", xamlNs);
                    keyFrameStartSetter.SetAttribute("Property", targetProperty);
                    if (!string.IsNullOrWhiteSpace(from))
                        keyFrameStartSetter.SetAttribute("Value", from);
                    keyFrameStart.AppendChild(keyFrameStartSetter);

                    var keyFrameEnd = doc.CreateElement("KeyFrame", xamlNs);
                    keyFrameEnd.SetAttribute("Cue", "100%");
                    var keyFrameEndSetter = doc.CreateElement("Setter", xamlNs);
                    keyFrameEndSetter.SetAttribute("Property", targetProperty);
                    keyFrameEndSetter.SetAttribute("Value", to);
                    keyFrameEnd.AppendChild(keyFrameEndSetter);

                    animation.AppendChild(keyFrameStart);
                    animation.AppendChild(keyFrameEnd);
                    beginAnimationActionProperty.AppendChild(animation);
                    beginAnimationAction.AppendChild(beginAnimationActionProperty);
                    behavior.AppendChild(beginAnimationAction);

                    if (stopStoryboardFallbackValues != null)
                    {
                        stopStoryboardFallbackValues[targetProperty] = to;
                    }

                    actionCount++;
                }
            }

            return actionCount;
        }

        /// <summary>
        /// Returns the type name of the owner element for the x:SetterTargetType directive.
        /// x:SetterTargetType is resolved against the DEFAULT xmlns (avaloniaui), so a custom
        /// control like vb:VBTextBlock must be written with its namespace prefix
        /// (e.g. "vb:VBTextBlock") - otherwise XamlX fails with
        /// "Unable to resolve type VBTextBlock from namespace https://github.com/avaloniaui".
        /// The prefix is looked up on the root element (the only place xmlns declarations are
        /// allowed by XamlX).
        /// </summary>
        private static string GetOwnerSetterTargetTypeName(XmlDocument doc, XmlElement ownerElement)
        {
            string localName = ownerElement.LocalName;
            string nsUri = ownerElement.NamespaceURI;

            if (string.IsNullOrEmpty(nsUri))
                return localName;

            // Find a prefix on the root that maps to the owner's namespace.
            if (doc?.DocumentElement != null)
            {
                foreach (XmlAttribute attr in doc.DocumentElement.Attributes)
                {
                    if (attr.Prefix != "xmlns")
                        continue;
                    if (string.Equals(attr.Value, nsUri, StringComparison.Ordinal))
                        return attr.LocalName + ":" + localName;
                }
            }

            return localName;
        }

        private static string ConvertRepeatBehaviorToIterationCount(string repeatBehavior)
        {
            if (string.IsNullOrWhiteSpace(repeatBehavior))
                return "1";

            if (string.Equals(repeatBehavior.Trim(), "Forever", StringComparison.OrdinalIgnoreCase))
                return "Infinite";

            return "1";
        }

        private static bool IsExplicitTrueLiteral(string value)
        {
            return string.Equals(value, "True", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "1", StringComparison.OrdinalIgnoreCase);
        }

        private static string TryInvertBooleanLiteral(string value)
        {
            if (string.Equals(value, "True", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "1", StringComparison.OrdinalIgnoreCase))
                return "False";

            if (string.Equals(value, "False", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "0", StringComparison.OrdinalIgnoreCase))
                return "True";

            return null;
        }

        /// <summary>
        /// Converts WPF element-level event triggers with storyboards into Xaml.Behaviors.
        /// WPF: &lt;Border.Triggers&gt;&lt;EventTrigger RoutedEvent="Border.Loaded"&gt;&lt;BeginStoryboard&gt;
        /// &lt;Storyboard&gt;...&lt;/Storyboard&gt;&lt;/BeginStoryboard&gt;&lt;/EventTrigger&gt;&lt;/Border.Triggers&gt;
        /// Avalonia: &lt;Interaction.Behaviors&gt;&lt;EventTriggerBehavior EventName="Loaded"&gt;
        /// &lt;BeginAnimationAction&gt;&lt;BeginAnimationAction.Animation&gt;&lt;Animation&gt;...
        /// Avalonia elements have no Triggers property and no BeginStoryboard/Storyboard
        /// infrastructure; EventTriggerBehavior + BeginAnimationAction (resolved from the
        /// default Avalonia xmlns) are the equivalent.
        /// </summary>
        private static string ConvertElementEventTriggerStoryboards(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml) || !xaml.Contains("Triggers", StringComparison.OrdinalIgnoreCase))
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                if (doc.DocumentElement == null)
                    return xaml;

                string xamlNs = GetDefaultXamlNamespace(doc);
                if (string.IsNullOrEmpty(xamlNs))
                    return xaml;

                bool changed = false;
                // NOTE: an undeclared owner prefix (e.g. <Border.Triggers> without xmlns:Border)
                // keeps the whole name as LocalName, so local-name() can be either "Triggers"
                // or "Owner.Triggers" - match with contains().
                var triggersElements = doc.SelectNodes("//*[contains(local-name(),'Triggers')]")?
                    .OfType<XmlElement>()
                    .ToList();
                if (triggersElements == null)
                    return xaml;

                foreach (var triggersElement in triggersElements)
                {
                    // Only the property-element form (Owner.Triggers). Style/ControlTheme/
                    // ControlTemplate trigger blocks are handled by their own passes.
                    if (!triggersElement.LocalName.EndsWith(".Triggers", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (string.Equals(triggersElement.LocalName, "Style.Triggers", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(triggersElement.LocalName, "ControlTheme.Triggers", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(triggersElement.LocalName, "ControlTemplate.Triggers", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(triggersElement.LocalName, "Template.Triggers", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var ownerElement = triggersElement.ParentNode as XmlElement;
                    if (ownerElement == null)
                        continue;

                    var eventTriggers = triggersElement
                        .ChildNodes
                        .OfType<XmlElement>()
                        .Where(e => string.Equals(e.LocalName, "EventTrigger", StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    foreach (var eventTrigger in eventTriggers)
                    {
                        string eventName = MapWpfRoutedEventToAvaloniaEventName(eventTrigger.GetAttribute("RoutedEvent"));
                        if (string.IsNullOrEmpty(eventName))
                            continue;

                        var behavior = doc.CreateElement("EventTriggerBehavior", xamlNs);
                        behavior.SetAttribute("EventName", eventName);

                        int actionCount = 0;
                        foreach (var storyboard in EnumerateEventTriggerStoryboards(eventTrigger))
                        {
                            foreach (var animation in storyboard
                                .ChildNodes
                                .OfType<XmlElement>()
                                .Where(e => string.Equals(e.LocalName, "DoubleAnimation", StringComparison.OrdinalIgnoreCase) ||
                                            string.Equals(e.LocalName, "ColorAnimation", StringComparison.OrdinalIgnoreCase)))
                            {
                                var action = BuildBeginAnimationAction(doc, xamlNs, ownerElement, animation);
                                if (action == null)
                                    continue;
                                behavior.AppendChild(action);
                                actionCount++;
                            }
                        }

                        if (actionCount > 0)
                        {
                            var behaviorsElement = ownerElement
                                .ChildNodes
                                .OfType<XmlElement>()
                                .FirstOrDefault(e => string.Equals(e.LocalName, "Interaction.Behaviors", StringComparison.OrdinalIgnoreCase));
                            if (behaviorsElement == null)
                            {
                                behaviorsElement = doc.CreateElement("Interaction.Behaviors", xamlNs);
                                ownerElement.AppendChild(behaviorsElement);
                            }
                            behaviorsElement.AppendChild(behavior);
                            triggersElement.RemoveChild(eventTrigger);
                            changed = true;
                        }
                    }

                    // Remove the Triggers element when no element children remain
                    // (whitespace-only text nodes don't count).
                    if (triggersElement.ChildNodes.OfType<XmlElement>().Count() == 0)
                        ownerElement.RemoveChild(triggersElement);
                }

                return changed ? doc.OuterXml : xaml;
            }
            catch (Exception)
            {
                return xaml;
            }
        }

        /// <summary>
        /// Maps a WPF RoutedEvent attribute value ("Border.Loaded", "MouseEnter", ...) to the
        /// corresponding Avalonia event name. Unknown events are passed through with the
        /// owner-type prefix stripped.
        /// </summary>
        private static string MapWpfRoutedEventToAvaloniaEventName(string routedEvent)
        {
            if (string.IsNullOrWhiteSpace(routedEvent))
                return null;

            string name = routedEvent.Trim();
            int dotIndex = name.LastIndexOf('.');
            if (dotIndex >= 0)
                name = name.Substring(dotIndex + 1);

            switch (name)
            {
                case "Loaded":
                    return "Loaded";
                case "MouseEnter":
                    return "PointerEntered";
                case "MouseLeave":
                    return "PointerExited";
                case "MouseDown":
                case "MouseLeftButtonDown":
                case "MouseRightButtonDown":
                    return "PointerPressed";
                case "MouseUp":
                case "MouseLeftButtonUp":
                case "MouseRightButtonUp":
                    return "PointerReleased";
                case "MouseMove":
                    return "PointerMoved";
                default:
                    return name;
            }
        }

        /// <summary>
        /// Enumerates the Storyboard elements of a WPF EventTrigger, both in the implicit
        /// form (BeginStoryboard children) and the explicit EventTrigger.Actions container form.
        /// </summary>
        private static IEnumerable<XmlElement> EnumerateEventTriggerStoryboards(XmlElement eventTrigger)
        {
            foreach (var container in new[] { eventTrigger }
                .Concat(eventTrigger
                    .ChildNodes
                    .OfType<XmlElement>()
                    .Where(e => string.Equals(e.LocalName, "Actions", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(e.LocalName, "EventTrigger.Actions", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(e.LocalName, "Trigger.Actions", StringComparison.OrdinalIgnoreCase))))
            {
                foreach (var beginStoryboard in container
                    .ChildNodes
                    .OfType<XmlElement>()
                    .Where(e => string.Equals(e.LocalName, "BeginStoryboard", StringComparison.OrdinalIgnoreCase)))
                {
                    var storyboard = beginStoryboard
                        .ChildNodes
                        .OfType<XmlElement>()
                        .FirstOrDefault(e => string.Equals(e.LocalName, "Storyboard", StringComparison.OrdinalIgnoreCase));
                    if (storyboard != null)
                        yield return storyboard;
                }
            }
        }

        /// <summary>
        /// Builds a BeginAnimationAction element from a WPF DoubleAnimation/ColorAnimation
        /// element (same output shape as AppendBeginStoryboardAnimations). Returns null if
        /// the animation cannot be converted.
        /// </summary>
        private static XmlElement BuildBeginAnimationAction(XmlDocument doc, string xamlNs, XmlElement ownerElement, XmlElement animationElement)
        {
            bool isColorAnimation = string.Equals(animationElement.LocalName, "ColorAnimation", StringComparison.OrdinalIgnoreCase);
            string targetProperty = isColorAnimation
                ? ConvertColorAnimationTargetProperty(animationElement.GetAttribute("Storyboard.TargetProperty"))
                : ConvertStoryboardTargetProperty(animationElement.GetAttribute("Storyboard.TargetProperty"));
            string from = animationElement.GetAttribute("From");
            string to = animationElement.GetAttribute("To");
            string duration = animationElement.GetAttribute("Duration");

            if (string.IsNullOrWhiteSpace(targetProperty)
                || string.IsNullOrWhiteSpace(to)
                || string.IsNullOrWhiteSpace(duration))
                return null;
            if (!isColorAnimation && string.IsNullOrWhiteSpace(from))
                return null;

            var beginAnimationAction = doc.CreateElement("BeginAnimationAction", xamlNs);
            var beginAnimationActionProperty = doc.CreateElement("BeginAnimationAction.Animation", xamlNs);
            var animation = doc.CreateElement("Animation", xamlNs);
            animation.SetAttribute("Duration", duration);
            animation.SetAttribute("IterationCount", ConvertRepeatBehaviorToIterationCount(animationElement.GetAttribute("RepeatBehavior")));
            animation.SetAttribute("FillMode", "Forward");
            animation.SetAttribute("SetterTargetType", "http://schemas.microsoft.com/winfx/2006/xaml", GetOwnerSetterTargetTypeName(doc, ownerElement));

            if (IsExplicitTrueLiteral(animationElement.GetAttribute("AutoReverse")))
            {
                animation.SetAttribute("PlaybackDirection", "Alternate");
            }

            var keyFrameStart = doc.CreateElement("KeyFrame", xamlNs);
            keyFrameStart.SetAttribute("Cue", "0%");
            var keyFrameStartSetter = doc.CreateElement("Setter", xamlNs);
            keyFrameStartSetter.SetAttribute("Property", targetProperty);
            if (!string.IsNullOrWhiteSpace(from))
                keyFrameStartSetter.SetAttribute("Value", from);
            keyFrameStart.AppendChild(keyFrameStartSetter);

            var keyFrameEnd = doc.CreateElement("KeyFrame", xamlNs);
            keyFrameEnd.SetAttribute("Cue", "100%");
            var keyFrameEndSetter = doc.CreateElement("Setter", xamlNs);
            keyFrameEndSetter.SetAttribute("Property", targetProperty);
            keyFrameEndSetter.SetAttribute("Value", to);
            keyFrameEnd.AppendChild(keyFrameEndSetter);

            animation.AppendChild(keyFrameStart);
            animation.AppendChild(keyFrameEnd);
            beginAnimationActionProperty.AppendChild(animation);
            beginAnimationAction.AppendChild(beginAnimationActionProperty);
            return beginAnimationAction;
        }

        /// <summary>
        /// Sets WPF's top-left transform origin explicitly where Avalonia would otherwise
        /// use its center default.
        /// </summary>
        private static string SetWpfRenderTransformOriginDefaults(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml)
                || xaml.IndexOf("RenderTransform", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return xaml;
            }

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                bool modified = false;
                foreach (var element in doc.SelectNodes("//*")
                    .OfType<XmlElement>()
                    .ToList())
                {
                    bool hasRenderTransformAttribute = element.HasAttribute("RenderTransform");
                    bool hasRenderTransformPropertyElement = element.ChildNodes
                        .OfType<XmlElement>()
                        .Any(child => child.LocalName.EndsWith(".RenderTransform", StringComparison.OrdinalIgnoreCase));

                    if ((hasRenderTransformAttribute || hasRenderTransformPropertyElement)
                        && !element.HasAttribute("RenderTransformOrigin"))
                    {
                        element.SetAttribute("RenderTransformOrigin", "0%,0%");
                        modified = true;
                    }
                }

                var setters = doc.SelectNodes("//*[local-name()='Setter']")
                    ?.OfType<XmlElement>()
                    .Where(setter => setter.GetAttribute("Property")
                        .EndsWith("RenderTransform", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (setters != null)
                {
                    foreach (var setter in setters)
                    {
                        XmlNode parent = setter.ParentNode;
                        string targetName = setter.GetAttribute("TargetName");
                        bool hasOriginSetter = parent?.ChildNodes
                            .OfType<XmlElement>()
                            .Any(sibling =>
                                string.Equals(sibling.LocalName, "Setter", StringComparison.OrdinalIgnoreCase)
                                && sibling.GetAttribute("Property")
                                    .EndsWith("RenderTransformOrigin", StringComparison.OrdinalIgnoreCase)
                                && string.Equals(
                                    sibling.GetAttribute("TargetName"),
                                    targetName,
                                    StringComparison.Ordinal))
                            == true;

                        if (hasOriginSetter)
                            continue;

                        XmlElement originSetter = doc.CreateElement("Setter", setter.NamespaceURI);
                        originSetter.SetAttribute("Property", "RenderTransformOrigin");
                        originSetter.SetAttribute("Value", "0%,0%");
                        if (!string.IsNullOrEmpty(targetName))
                            originSetter.SetAttribute("TargetName", targetName);

                        parent?.InsertAfter(originSetter, setter);
                        modified = true;
                    }
                }

                return modified ? doc.OuterXml : xaml;
            }
            catch
            {
                return xaml;
            }
        }

        /// <summary>
        /// Converts WPF RenderTransformOrigin (always relative 0..1 coordinates) to the
        /// Avalonia RelativePoint percentage form: "0.5, 0.5" -> "50%,50%". Avalonia
        /// interprets plain numbers as absolute pixels, so relative origins must be
        /// written with '%' units. Values already containing '%' are kept unchanged.
        /// </summary>
        private static string ConvertRenderTransformOrigin(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml) || !xaml.Contains("RenderTransformOrigin=", StringComparison.OrdinalIgnoreCase))
                return xaml;

            return Regex.Replace(
                xaml,
                @"RenderTransformOrigin\s*=\s*""([^""]*)""",
                match =>
                {
                    string value = match.Groups[1].Value;
                    string[] parts = value.Split(',');
                    if (parts.Length != 2)
                        return match.Value;

                    string result = "";
                    foreach (string part in parts)
                    {
                        string trimmed = part.Trim();
                        if (trimmed.Contains("%"))
                        {
                            result += trimmed;
                        }
                        else if (double.TryParse(trimmed, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double relative))
                        {
                            result += Math.Round(relative * 100.0, 3).ToString(System.Globalization.CultureInfo.InvariantCulture) + "%";
                        }
                        else
                        {
                            return match.Value;
                        }
                        result += ",";
                    }
                    return "RenderTransformOrigin=\"" + result.TrimEnd(',') + "\"";
                },
                RegexOptions.IgnoreCase);
        }

        private static string NormalizeTriggerPropertyValue(string normalizedPropertyName, string propertyValue)
        {
            if (!string.Equals(normalizedPropertyName, "IsVisible", StringComparison.OrdinalIgnoreCase))
                return propertyValue;

            if (string.Equals(propertyValue, "Visible", StringComparison.OrdinalIgnoreCase))
                return "True";

            if (string.Equals(propertyValue, "Hidden", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(propertyValue, "Collapsed", StringComparison.OrdinalIgnoreCase))
                return "False";

            return propertyValue;
        }

        private static bool IsTrueLiteral(string value)
        {
            return string.IsNullOrWhiteSpace(value) ||
                   string.Equals(value, "True", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(value, "1", StringComparison.OrdinalIgnoreCase);
        }

        private static bool BindingElementHasConverter(XmlElement bindingElement)
        {
            if (bindingElement == null)
                return false;

            if (bindingElement.HasAttribute("Converter"))
                return true;

            return bindingElement
                .ChildNodes
                .OfType<XmlElement>()
                .Any(e => e.LocalName.EndsWith(".Converter", StringComparison.OrdinalIgnoreCase));
        }

        private static XmlElement CreateBindingElementFromMarkup(XmlDocument doc, string xamlNs, string markup)
        {
            if (doc == null || string.IsNullOrWhiteSpace(markup))
                return null;

            var extension = ParseMarkupExtension(markup);
            if (extension == null || string.IsNullOrWhiteSpace(extension.TypeName))
                return null;

            var bindingElement = CreateElementWithResolvedNamespace(doc, xamlNs, extension.TypeName);
            if (bindingElement == null)
                return null;

            // Positional markup argument, e.g. {Binding Status, ...}: for Binding elements
            // the positional value is the binding path and MUST be emitted as Path,
            // otherwise the binding loses its source property.
            if (!string.IsNullOrWhiteSpace(extension.PositionalValue) &&
                string.Equals(extension.TypeName, "Binding", StringComparison.OrdinalIgnoreCase) &&
                !bindingElement.HasAttribute("Path"))
            {
                bindingElement.SetAttribute("Path", extension.PositionalValue);
            }

            foreach (var kvp in extension.Properties)
            {
                if (string.Equals(kvp.Key, "Converter", StringComparison.OrdinalIgnoreCase))
                {
                    if (!TryAppendConverterFromMarkup(doc, xamlNs, bindingElement, kvp.Value))
                        return null;
                    continue;
                }

                bindingElement.SetAttribute(kvp.Key, StripSurroundingQuotes(kvp.Value));
            }

            return bindingElement;
        }

        /// <summary>
        /// Removes surrounding single quotes from a markup argument value.
        /// In WPF markup extensions, ConverterParameter='Alarm' denotes the literal Alarm;
        /// when emitted as an XML attribute the quotes must not be kept, otherwise value
        /// comparisons (e.g. ObjectEqualsConverter) compare against 'Alarm' incl. quotes.
        /// </summary>
        private static string StripSurroundingQuotes(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length < 2)
                return value;

            if ((value.StartsWith("'", StringComparison.Ordinal) && value.EndsWith("'", StringComparison.Ordinal)) ||
                (value.StartsWith("\"", StringComparison.Ordinal) && value.EndsWith("\"", StringComparison.Ordinal)))
                return value.Substring(1, value.Length - 2);

            return value;
        }

        private static bool TryAppendConverterFromMarkup(XmlDocument doc, string xamlNs, XmlElement owner, string converterMarkup)
        {
            if (doc == null || owner == null || string.IsNullOrWhiteSpace(converterMarkup))
                return false;

            var converterExtension = ParseMarkupExtension(converterMarkup);
            if (converterExtension == null || string.IsNullOrWhiteSpace(converterExtension.TypeName))
                return false;

            var converterProperty = CreateElementWithResolvedNamespace(doc, xamlNs, $"{owner.Name}.Converter");
            var converterElement = CreateElementWithResolvedNamespace(doc, xamlNs, converterExtension.TypeName);
            if (converterProperty == null || converterElement == null)
                return false;

            foreach (var kvp in converterExtension.Properties)
            {
                converterElement.SetAttribute(kvp.Key, kvp.Value);
            }

            // Positional markup argument, e.g. {StaticResource TimelineStatusConverter}:
            // the parser stores it as PositionalValue. For StaticResource it is the
            // resource key and MUST be emitted as ResourceKey, otherwise Avalonia throws
            // 'StaticResourceExtension.ResourceKey must be set.' at load time.
            if (!string.IsNullOrWhiteSpace(converterExtension.PositionalValue) &&
                converterElement.HasAttribute("ResourceKey") == false)
            {
                converterElement.SetAttribute("ResourceKey", converterExtension.PositionalValue);
            }

            converterProperty.AppendChild(converterElement);
            owner.AppendChild(converterProperty);
            return true;
        }

        private static XmlElement CreateElementWithResolvedNamespace(XmlDocument doc, string fallbackNamespace, string qualifiedName)
        {
            if (doc == null || string.IsNullOrWhiteSpace(qualifiedName))
                return null;

            string prefix = string.Empty;
            string localName = qualifiedName;

            int colonIndex = qualifiedName.IndexOf(':');
            if (colonIndex > 0 && colonIndex < qualifiedName.Length - 1)
            {
                prefix = qualifiedName.Substring(0, colonIndex);
                localName = qualifiedName.Substring(colonIndex + 1);
            }

            string namespaceUri = fallbackNamespace;
            if (doc.DocumentElement != null)
            {
                if (string.IsNullOrEmpty(prefix))
                {
                    string defaultNamespace = GetDefaultXamlNamespace(doc);
                    if (!string.IsNullOrWhiteSpace(defaultNamespace))
                    {
                        namespaceUri = defaultNamespace;
                    }
                }
                else
                {
                    string mappedNamespace = doc.DocumentElement.GetNamespaceOfPrefix(prefix);
                    if (!string.IsNullOrWhiteSpace(mappedNamespace))
                    {
                        namespaceUri = mappedNamespace;
                    }
                }
            }

            return string.IsNullOrEmpty(prefix)
                ? doc.CreateElement(localName, namespaceUri)
                : doc.CreateElement(prefix, localName, namespaceUri);
        }

        private static string GetDefaultXamlNamespace(XmlDocument doc)
        {
            if (doc?.DocumentElement == null)
                return string.Empty;

            string defaultNamespace = doc.DocumentElement.GetNamespaceOfPrefix(string.Empty);
            if (!string.IsNullOrWhiteSpace(defaultNamespace))
                return defaultNamespace;

            return doc.DocumentElement.NamespaceURI ?? string.Empty;
        }

        private sealed class ParsedMarkupExtension
        {
            public string TypeName { get; set; }

            // Positional (unnamed) argument, e.g. the resource key in
            // {StaticResource SomeKey}. Null when only named properties exist.
            public string PositionalValue { get; set; }

            public Dictionary<string, string> Properties { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        private static ParsedMarkupExtension ParseMarkupExtension(string markup)
        {
            if (string.IsNullOrWhiteSpace(markup))
                return null;

            string text = markup.Trim();
            if (!text.StartsWith("{", StringComparison.Ordinal) || !text.EndsWith("}", StringComparison.Ordinal))
                return null;

            text = text.Substring(1, text.Length - 2).Trim();
            if (string.IsNullOrWhiteSpace(text))
                return null;

            int splitIndex = text.IndexOfAny(new[] { ' ', ',' });
            string typeName = splitIndex < 0 ? text : text.Substring(0, splitIndex).Trim();
            if (string.IsNullOrWhiteSpace(typeName))
                return null;

            var parsed = new ParsedMarkupExtension
            {
                TypeName = typeName
            };

            if (splitIndex < 0)
                return parsed;

            string propertyText = text.Substring(splitIndex).Trim();
            foreach (var part in SplitTopLevel(propertyText, ','))
            {
                string assignment = part?.Trim();
                if (string.IsNullOrWhiteSpace(assignment))
                    continue;

                int equalsIndex = assignment.IndexOf('=');
                if (equalsIndex <= 0 || equalsIndex >= assignment.Length - 1)
                {
                    // No '=' -> positional argument, e.g. the resource key in
                    // {StaticResource SomeKey}. Store it separately so callers can
                    // map it to the extension's default property (ResourceKey).
                    if (parsed.PositionalValue == null)
                        parsed.PositionalValue = Unquote(assignment);
                    continue;
                }

                string key = assignment.Substring(0, equalsIndex).Trim();
                string value = assignment.Substring(equalsIndex + 1).Trim();

                if (!string.IsNullOrWhiteSpace(key))
                    parsed.Properties[key] = Unquote(value);
            }

            return parsed;
        }

        private static string Unquote(string value)
        {
            if (value == null)
                return null;
            if (value.Length >= 2 && value.StartsWith("\"", StringComparison.Ordinal) && value.EndsWith("\"", StringComparison.Ordinal))
                return value.Substring(1, value.Length - 2);
            return value;
        }

        private static List<string> SplitTopLevel(string input, char separator)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(input))
                return result;

            var sb = new StringBuilder();
            int braceDepth = 0;
            bool inQuotes = false;

            foreach (char ch in input)
            {
                if (ch == '"')
                {
                    inQuotes = !inQuotes;
                    sb.Append(ch);
                    continue;
                }

                if (!inQuotes)
                {
                    if (ch == '{')
                        braceDepth++;
                    else if (ch == '}' && braceDepth > 0)
                        braceDepth--;

                    if (ch == separator && braceDepth == 0)
                    {
                        result.Add(sb.ToString());
                        sb.Clear();
                        continue;
                    }
                }

                sb.Append(ch);
            }

            if (sb.Length > 0)
                result.Add(sb.ToString());

            return result;
        }

        private static string ConvertRadialGradientBrushValuesToPercent(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                var brushNodes = doc.SelectNodes("//*[local-name()='RadialGradientBrush']");
                if (brushNodes == null || brushNodes.Count == 0)
                    return xaml;

                foreach (var brush in brushNodes.OfType<XmlNode>().OfType<XmlElement>())
                {
                    ConvertPercentAttribute(brush, "RadiusX");
                    ConvertPercentAttribute(brush, "RadiusY");
                    ConvertPercentPointAttribute(brush, "Center");
                    ConvertPercentPointAttribute(brush, "GradientOrigin");
                }

                return doc.OuterXml;
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        private static string ConvertRelativeTransformsToTransforms(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                // Convert property elements like <RadialGradientBrush.RelativeTransform>...</...>
                // into <RadialGradientBrush.Transform>...</...>.
                var relativeTransformElements = doc.SelectNodes("//*[contains(local-name(), '.RelativeTransform')]");
                if (relativeTransformElements != null)
                {
                    foreach (var element in relativeTransformElements.OfType<XmlNode>().OfType<XmlElement>().ToList())
                    {
                        if (element.LocalName.EndsWith(".RelativeTransform", StringComparison.OrdinalIgnoreCase))
                        {
                            if (IsEmptyRelativeTransformElement(element))
                            {
                                element.ParentNode?.RemoveChild(element);
                                continue;
                            }

                            string transformedLocalName = element.LocalName.Substring(0, element.LocalName.Length - ".RelativeTransform".Length) + ".Transform";
                            var replacement = doc.CreateElement(element.Prefix, transformedLocalName, element.NamespaceURI);

                            if (element.HasAttributes)
                            {
                                foreach (XmlAttribute attribute in element.Attributes)
                                {
                                    var copied = doc.CreateAttribute(attribute.Prefix, attribute.LocalName, attribute.NamespaceURI);
                                    copied.Value = attribute.Value;
                                    replacement.Attributes.Append(copied);
                                }
                            }

                            while (element.HasChildNodes)
                            {
                                replacement.AppendChild(element.FirstChild);
                            }

                            element.ParentNode?.ReplaceChild(replacement, element);
                        }
                    }
                }

                // Convert attribute usage: RelativeTransform="..." -> Transform="..."
                var allElements = doc.SelectNodes("//*");
                if (allElements != null)
                {
                    foreach (var element in allElements.OfType<XmlNode>().OfType<XmlElement>())
                    {
                        var relativeTransformAttributes = element.Attributes
                            .OfType<XmlAttribute>()
                            .Where(a => string.Equals(a.LocalName, "RelativeTransform", StringComparison.OrdinalIgnoreCase))
                            .ToList();

                        foreach (var attribute in relativeTransformAttributes)
                        {
                            if (string.IsNullOrWhiteSpace(attribute.Value))
                            {
                                element.Attributes.Remove(attribute);
                                continue;
                            }

                            bool hasTransformAlready = element.Attributes
                                .OfType<XmlAttribute>()
                                .Any(a => string.Equals(a.LocalName, "Transform", StringComparison.OrdinalIgnoreCase) &&
                                          string.Equals(a.NamespaceURI, attribute.NamespaceURI, StringComparison.Ordinal));

                            if (!hasTransformAlready)
                            {
                                var transformedAttribute = doc.CreateAttribute(attribute.Prefix, "Transform", attribute.NamespaceURI);
                                transformedAttribute.Value = attribute.Value;
                                element.Attributes.Append(transformedAttribute);
                            }

                            element.Attributes.Remove(attribute);
                        }
                    }
                }

                return doc.OuterXml;
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        private static string RemoveUnsupportedVirtualizationAttributes(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                var allElements = doc.SelectNodes("//*");
                if (allElements == null || allElements.Count == 0)
                    return xaml;

                foreach (var element in allElements.OfType<XmlNode>().OfType<XmlElement>())
                {
                    // Remove by local-name so both prefixed and unprefixed forms are handled.
                    var attributesToRemove = element.Attributes
                        .OfType<XmlAttribute>()
                        .Where(a =>
                            string.Equals(a.LocalName, "VirtualizingStackPanel.IsVirtualizing", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(a.LocalName, "VirtualizingStackPanel.VirtualizationMode", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(a.LocalName, "EnableRowVirtualization", StringComparison.OrdinalIgnoreCase) ||
                            // WPF-only: switches between TextBox templates with/without validation triggers.
                            // The Avalonia port has a single template, so the attribute has no effect.
                            string.Equals(a.LocalName, "OverrideTemplateTrigger", StringComparison.OrdinalIgnoreCase) ||
                            // WPF-only presentation properties: Avalonia's TemplatedControl does not
                            // define HorizontalContentAlignment/VerticalContentAlignment as regular
                            // properties (they exist only in specific templates), so setting them on
                            // arbitrary controls like VBDataGrid fails XAML compilation.
                            string.Equals(a.LocalName, "HorizontalContentAlignment", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(a.LocalName, "VerticalContentAlignment", StringComparison.OrdinalIgnoreCase) ||
                            // WPF TextBox properties not present on Avalonia's MaskedTextBox-based
                            // VBTextBox (Avalonia TextBox has no VerticalScrollBarVisibility/AcceptsReturn
                            // as styled properties on the control itself).
                            string.Equals(a.LocalName, "VerticalScrollBarVisibility", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(a.LocalName, "HorizontalScrollBarVisibility", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(a.LocalName, "AcceptsReturn", StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    foreach (var attribute in attributesToRemove)
                    {
                        element.Attributes.Remove(attribute);
                    }
                }

                return doc.OuterXml;
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        private static string ConvertComboBoxSelectionAttributes(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                string xamlNs = GetDefaultXamlNamespace(doc);
                if (string.IsNullOrEmpty(xamlNs))
                    return xaml;

                var elements = doc.SelectNodes("//*");
                if (elements == null || elements.Count == 0)
                    return xaml;

                foreach (var element in elements.OfType<XmlNode>().OfType<XmlElement>())
                {
                    bool isComboBox =
                        string.Equals(element.LocalName, "ComboBox", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(element.LocalName, "VBComboBox", StringComparison.OrdinalIgnoreCase);

                    // WPF DataGridComboBoxColumn has SelectedValuePath, but the Avalonia port
                    // (VBDataGridComboBoxColumn) only supports SelectedValueBinding.
                    bool isDataGridComboColumn =
                        string.Equals(element.LocalName, "DataGridComboBoxColumn", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(element.LocalName, "VBDataGridComboBoxColumn", StringComparison.OrdinalIgnoreCase);

                    if (!isComboBox && !isDataGridComboColumn)
                        continue;

                    // WPF: SelectedValuePath="MaterialWFID"
                    // Avalonia: SelectedValueBinding="{Binding Path=MaterialWFID}"
                    if (element.HasAttribute("SelectedValuePath"))
                    {
                        string selectedValuePath = element.GetAttribute("SelectedValuePath")?.Trim();

                        if (!string.IsNullOrWhiteSpace(selectedValuePath) && !element.HasAttribute("SelectedValueBinding"))
                        {
                            element.SetAttribute("SelectedValueBinding", $"{{Binding Path={selectedValuePath}}}");
                        }

                        element.RemoveAttribute("SelectedValuePath");
                    }

                    // DataGrid columns support DisplayMemberPath natively in Avalonia
                    // (VBDataGridComboBoxColumn.DisplayMemberPath), so keep the attribute.
                    if (isDataGridComboColumn)
                        continue;

                    // WPF: DisplayMemberPath="Name"
                    // Avalonia: <*.ItemTemplate><DataTemplate><TextBlock Text="{Binding Path=Name}"/></DataTemplate></*.ItemTemplate>
                    if (!element.HasAttribute("DisplayMemberPath"))
                        continue;

                    string displayMemberPath = element.GetAttribute("DisplayMemberPath")?.Trim();
                    element.RemoveAttribute("DisplayMemberPath");

                    if (string.IsNullOrWhiteSpace(displayMemberPath))
                        continue;

                    bool hasItemTemplate = element
                        .ChildNodes
                        .OfType<XmlElement>()
                        .Any(e => e.LocalName.EndsWith(".ItemTemplate", StringComparison.OrdinalIgnoreCase));

                    if (hasItemTemplate)
                        continue;

                    XmlElement itemTemplateProperty;
                    if (string.IsNullOrEmpty(element.Prefix))
                    {
                        itemTemplateProperty = doc.CreateElement($"{element.LocalName}.ItemTemplate", element.NamespaceURI);
                    }
                    else
                    {
                        itemTemplateProperty = doc.CreateElement(element.Prefix, $"{element.LocalName}.ItemTemplate", element.NamespaceURI);
                    }

                    var dataTemplate = doc.CreateElement("DataTemplate", xamlNs);
                    var textBlock = doc.CreateElement("TextBlock", xamlNs);
                    textBlock.SetAttribute("Text", $"{{Binding Path={displayMemberPath}}}");

                    dataTemplate.AppendChild(textBlock);
                    itemTemplateProperty.AppendChild(dataTemplate);
                    element.AppendChild(itemTemplateProperty);
                }

                return doc.OuterXml;
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        private static string ConvertPopupAttributes(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                var elements = doc.SelectNodes("//*");
                if (elements == null || elements.Count == 0)
                    return xaml;

                foreach (var element in elements.OfType<XmlNode>().OfType<XmlElement>())
                {
                    if (!string.Equals(element.LocalName, "Popup", StringComparison.OrdinalIgnoreCase))
                        continue;

                    // WPF: StaysOpen="False" (popup closes on outside click)
                    // Avalonia: IsLightDismissEnabled="True"
                    if (element.HasAttribute("StaysOpen"))
                    {
                        string staysOpen = element.GetAttribute("StaysOpen")?.Trim();
                        element.RemoveAttribute("StaysOpen");

                        bool parsed = bool.TryParse(staysOpen, out var staysOpenValue);
                        if (parsed && !staysOpenValue && !element.HasAttribute("IsLightDismissEnabled"))
                        {
                            element.SetAttribute("IsLightDismissEnabled", "True");
                        }
                    }

                    // Avalonia Popup has no PopupAnimation property.
                    if (element.HasAttribute("PopupAnimation"))
                    {
                        element.RemoveAttribute("PopupAnimation");
                    }
                }

                return doc.OuterXml;
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        private static string AddImplicitKeysToResourceControlThemes(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                string xamlNs = GetDefaultXamlNamespace(doc);
                if (string.IsNullOrEmpty(xamlNs))
                    return xaml;

                var resourcesNodes = doc.SelectNodes("//*[contains(local-name(), '.Resources')]");
                if (resourcesNodes == null || resourcesNodes.Count == 0)
                    return xaml;

                bool modified = false;

                foreach (var resourcesElement in resourcesNodes.OfType<XmlNode>().OfType<XmlElement>())
                {
                    if (!resourcesElement.LocalName.EndsWith(".Resources", StringComparison.OrdinalIgnoreCase))
                        continue;

                    foreach (var child in resourcesElement.ChildNodes.OfType<XmlElement>().ToList())
                    {
                        if (!string.Equals(child.LocalName, "ControlTheme", StringComparison.OrdinalIgnoreCase))
                            continue;

                        // Skip if a key is already present (x:Key or Key).
                        if (child.HasAttribute("x:Key") || child.HasAttribute("Key"))
                            continue;

                        string targetType = child.GetAttribute("TargetType");
                        if (string.IsNullOrWhiteSpace(targetType))
                            continue;

                        // TargetType is a markup extension string like "{x:Type vb:VBHeader}";
                        // strip the wrapper so the key becomes "{x:Type vb:VBHeader}".
                        targetType = targetType.Trim();
                        if (targetType.StartsWith("{", StringComparison.Ordinal) && targetType.EndsWith("}", StringComparison.Ordinal))
                        {
                            targetType = targetType.Substring(1, targetType.Length - 2).Trim();
                            if (targetType.StartsWith("x:Type", StringComparison.OrdinalIgnoreCase))
                                targetType = targetType.Substring("x:Type".Length).Trim();
                        }

                        if (string.IsNullOrWhiteSpace(targetType))
                            continue;

                        // WPF implicit style key: TargetType. Avalonia: x:Key="{x:Type TargetType}".
                        // Create the attribute in the x: namespace so it serializes as x:Key
                        // (SetAttribute("x:Key", ...) would emit a literal "x:Key" local name).
                        var keyAttr = doc.CreateAttribute("x", "Key", "http://schemas.microsoft.com/winfx/2006/xaml");
                        keyAttr.Value = $"{{x:Type {targetType}}}";
                        child.Attributes.Append(keyAttr);
                        modified = true;
                    }
                }

                return modified ? doc.OuterXml : xaml;
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        private static string AddBasedOnToKeyedResourceControlThemes(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                var resourcesNodes = doc.SelectNodes("//*[contains(local-name(), '.Resources')]");
                if (resourcesNodes == null || resourcesNodes.Count == 0)
                    return xaml;

                bool modified = false;

                foreach (var resourcesElement in resourcesNodes.OfType<XmlNode>().OfType<XmlElement>())
                {
                    foreach (var controlTheme in resourcesElement.ChildNodes
                        .OfType<XmlElement>()
                        .Where(e => string.Equals(e.LocalName, "ControlTheme", StringComparison.OrdinalIgnoreCase)))
                    {
                        if (controlTheme.HasAttribute("BasedOn"))
                            continue;

                        string key = controlTheme.GetAttribute("x:Key");
                        string targetType = NormalizeControlThemeTargetType(controlTheme.GetAttribute("TargetType"));
                        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(targetType))
                            continue;

                        string implicitKey = $"{{x:Type {targetType}}}";
                        if (string.Equals(key, implicitKey, StringComparison.OrdinalIgnoreCase))
                            continue;

                        controlTheme.SetAttribute("BasedOn", $"{{StaticResource {{x:Type {targetType}}}}}");
                        modified = true;
                    }
                }

                return modified ? doc.OuterXml : xaml;
            }
            catch
            {
                return xaml;
            }
        }

        private static string NormalizeControlThemeTargetType(string targetType)
        {
            targetType = targetType?.Trim();
            if (string.IsNullOrWhiteSpace(targetType))
                return targetType;

            if (targetType.StartsWith("{", StringComparison.Ordinal) &&
                targetType.EndsWith("}", StringComparison.Ordinal))
            {
                targetType = targetType.Substring(1, targetType.Length - 2).Trim();
                if (targetType.StartsWith("x:Type", StringComparison.OrdinalIgnoreCase))
                    targetType = targetType.Substring("x:Type".Length).Trim();
            }

            return targetType;
        }

        /// <summary>
        /// Extracts DataTriggers that set ControlMode from a column's EditingElementStyle
        /// ControlTheme into ConditionalControlMode* attributes on the column element.
        /// Handles both the WPF form (Style.Triggers/ControlTheme.Triggers with DataTrigger)
        /// and the already-converted behaviors form (Interaction.Behaviors with
        /// DataTriggerBehavior/ChangePropertyAction). The trigger elements are removed.
        /// </summary>
        private static bool ExtractConditionalControlModeFromColumnTheme(XmlElement controlTheme, XmlElement ownerElement)
        {
            bool extracted = false;

            // WPF form: <Style.Triggers>/<ControlTheme.Triggers> with <DataTrigger>.
            var triggersElement = controlTheme
                .ChildNodes
                .OfType<XmlElement>()
                .FirstOrDefault(e => string.Equals(e.LocalName, "Style.Triggers", StringComparison.OrdinalIgnoreCase) ||
                                      string.Equals(e.LocalName, "ControlTheme.Triggers", StringComparison.OrdinalIgnoreCase));

            if (triggersElement != null)
            {
                foreach (var dataTrigger in triggersElement
                    .ChildNodes
                    .OfType<XmlElement>()
                    .Where(e => string.Equals(e.LocalName, "DataTrigger", StringComparison.OrdinalIgnoreCase)))
                {
                    extracted |= ExtractConditionalControlMode(
                        ownerElement,
                        ExtractBindingPathFromMarkup(dataTrigger.GetAttribute("Binding")),
                        dataTrigger.GetAttribute("Value"),
                        dataTrigger
                            .ChildNodes
                            .OfType<XmlElement>()
                            .FirstOrDefault(e => string.Equals(e.LocalName, "Setter", StringComparison.OrdinalIgnoreCase) &&
                                                  string.Equals(e.GetAttribute("Property"), "ControlMode", StringComparison.OrdinalIgnoreCase))
                            ?.GetAttribute("Value"));
                }

                controlTheme.RemoveChild(triggersElement);
            }

            // Already-converted behaviors form: <Interaction.Behaviors> with DataTriggerBehavior.
            var behaviorsElement = controlTheme
                .ChildNodes
                .OfType<XmlElement>()
                .FirstOrDefault(e => string.Equals(e.LocalName, "Interaction.Behaviors", StringComparison.OrdinalIgnoreCase));

            if (behaviorsElement != null)
            {
                foreach (var behavior in behaviorsElement
                    .ChildNodes
                    .OfType<XmlElement>()
                    .Where(e => string.Equals(e.LocalName, "DataTriggerBehavior", StringComparison.OrdinalIgnoreCase)))
                {
                    extracted |= ExtractConditionalControlMode(
                        ownerElement,
                        ExtractBindingPathFromMarkup(behavior.GetAttribute("Binding")),
                        behavior.GetAttribute("Value"),
                        behavior
                            .ChildNodes
                            .OfType<XmlElement>()
                            .FirstOrDefault(e => string.Equals(e.LocalName, "ChangePropertyAction", StringComparison.OrdinalIgnoreCase) &&
                                                  string.Equals(e.GetAttribute("PropertyName"), "ControlMode", StringComparison.OrdinalIgnoreCase))
                            ?.GetAttribute("Value"));
                }

                controlTheme.RemoveChild(behaviorsElement);
            }

            return extracted;
        }

        /// <summary>
        /// Writes one conditional ControlMode mapping (path == conditionValue ? mode : other)
        /// into ConditionalControlMode* attributes on the column element. First trigger wins.
        /// </summary>
        private static bool ExtractConditionalControlMode(XmlElement ownerElement, string path, string conditionValue, string mode)
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(mode))
                return false;

            bool conditionTrue = string.IsNullOrWhiteSpace(conditionValue) || IsTrueLiteral(conditionValue);

            if (!ownerElement.HasAttribute("ConditionalControlModePath"))
                ownerElement.SetAttribute("ConditionalControlModePath", path);

            if (!ownerElement.HasAttribute("ConditionalControlModeTrueMode"))
                ownerElement.SetAttribute("ConditionalControlModeTrueMode", conditionTrue ? mode : "Enabled");

            if (!ownerElement.HasAttribute("ConditionalControlModeFalseMode"))
                ownerElement.SetAttribute("ConditionalControlModeFalseMode", conditionTrue ? "Enabled" : mode);

            return true;
        }

        /// <summary>
        /// Renames WPF DataGrid column *.EditingElementStyle property elements (e.g.
        /// &lt;DataGridTextColumn.EditingElementStyle&gt;) to plain EditingElementStyle
        /// property elements in the owner's namespace. The WPF owner-type prefix must not
        /// be kept: Avalonia's own DataGridTextColumn has no EditingElementStyle property,
        /// so XamlX would fail with "Unable to resolve suitable regular or attached
        /// property EditingElementStyle". VBDataGridTextColumn supports EditingElementStyle
        /// as a ControlTheme property which is applied to the generated editing VBTextBox.
        /// On column types without an EditingElementStyle equivalent the element is removed.
        /// </summary>
        private static string ConvertDataGridColumnEditingElementStyle(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml) || !xaml.Contains("EditingElementStyle", StringComparison.OrdinalIgnoreCase))
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                var styleNodes = doc.SelectNodes("//*[contains(local-name(), '.EditingElementStyle')]");
                if (styleNodes == null || styleNodes.Count == 0)
                    return xaml;

                foreach (var styleElement in styleNodes.OfType<XmlNode>().OfType<XmlElement>().ToList())
                {
                    var ownerElement = styleElement.ParentNode as XmlElement;
                    if (ownerElement == null)
                        continue;

                    bool isTextColumn = string.Equals(ownerElement.LocalName, "VBDataGridTextColumn", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(ownerElement.LocalName, "DataGridTextColumn", StringComparison.OrdinalIgnoreCase);

                    if (isTextColumn)
                    {
                        // Extract ControlMode DataTriggers into column attributes: behaviors
                        // inside a ControlTheme never activate (a ControlTheme is not part of
                        // the visual tree), so the trigger is applied as a binding on the
                        // generated editing element instead (see ApplyConditionalControlModeBinding).
                        var controlTheme = styleElement
                            .ChildNodes
                            .OfType<XmlElement>()
                            .FirstOrDefault(e => string.Equals(e.LocalName, "ControlTheme", StringComparison.OrdinalIgnoreCase) ||
                                                  string.Equals(e.LocalName, "Style", StringComparison.OrdinalIgnoreCase));

                        bool extractedControlMode = controlTheme != null &&
                            ExtractConditionalControlModeFromColumnTheme(controlTheme, ownerElement);

                        // XamlX resolves the owner type of a dotted property element by name,
                        // so the WPF owner prefix must be replaced with the actual column type
                        // name: <DataGridTextColumn.EditingElementStyle> resolves an attached
                        // property on Avalonia's DataGridTextColumn (which has none), while
                        // <VBDataGridTextColumn.EditingElementStyle> resolves the regular
                        // EditingElementStyle property of the VB column.
                        // If the ControlTheme is empty after trigger extraction, the whole
                        // property element is removed.
                        bool controlThemeIsEmpty = controlTheme != null &&
                            !controlTheme.ChildNodes.OfType<XmlElement>().Any();

                        if (controlThemeIsEmpty)
                            ownerElement.RemoveChild(styleElement);
                        else
                        {
                            var renamed = doc.CreateElement(ownerElement.Prefix,
                                ownerElement.LocalName + ".EditingElementStyle", ownerElement.NamespaceURI);
                            while (styleElement.HasChildNodes)
                                renamed.AppendChild(styleElement.FirstChild);
                            ownerElement.ReplaceChild(renamed, styleElement);
                        }
                    }
                    else if (ownerElement.LocalName.EndsWith("Column", StringComparison.OrdinalIgnoreCase))
                    {
                        // No EditingElementStyle equivalent on this column type.
                        ownerElement.RemoveChild(styleElement);
                    }
                }

                return doc.OuterXml;
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        private static string ConvertDataGridTextColumnElementStyle(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                var styleNodes = doc.SelectNodes("//*[contains(local-name(), '.ElementStyle')]");
                if (styleNodes == null || styleNodes.Count == 0)
                    return xaml;

                foreach (var styleElement in styleNodes.OfType<XmlNode>().OfType<XmlElement>().ToList())
                {
                    if (!styleElement.LocalName.EndsWith(".ElementStyle", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var ownerElement = styleElement.ParentNode as XmlElement;
                    if (ownerElement == null)
                        continue;

                    bool isTextColumn = string.Equals(ownerElement.LocalName, "VBDataGridTextColumn", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(ownerElement.LocalName, "DataGridTextColumn", StringComparison.OrdinalIgnoreCase);
                    bool isDateTimeColumn = string.Equals(ownerElement.LocalName, "VBDataGridDateTimeColumn", StringComparison.OrdinalIgnoreCase);
                    bool isComboBoxColumn = string.Equals(ownerElement.LocalName, "VBDataGridComboBoxColumn", StringComparison.OrdinalIgnoreCase);
                    bool isCheckBoxColumn = string.Equals(ownerElement.LocalName, "VBDataGridCheckBoxColumn", StringComparison.OrdinalIgnoreCase);
                    bool isACValueColumn = string.Equals(ownerElement.LocalName, "VBDataGridACValueColumn", StringComparison.OrdinalIgnoreCase);

                    if (!(isTextColumn || isDateTimeColumn || isComboBoxColumn || isCheckBoxColumn || isACValueColumn))
                        continue;

                    var controlTheme = styleElement
                        .ChildNodes
                        .OfType<XmlElement>()
                        .FirstOrDefault(e => string.Equals(e.LocalName, "ControlTheme", StringComparison.OrdinalIgnoreCase));

                    if (controlTheme == null)
                        continue;

                    foreach (var setter in controlTheme
                        .ChildNodes
                        .OfType<XmlElement>()
                        .Where(e => string.Equals(e.LocalName, "Setter", StringComparison.OrdinalIgnoreCase)))
                    {
                        string propertyName = setter.GetAttribute("Property");
                        string propertyValue = setter.GetAttribute("Value");

                        if (string.Equals(propertyName, "Foreground", StringComparison.OrdinalIgnoreCase)
                            && !string.IsNullOrWhiteSpace(propertyValue)
                            && !ownerElement.HasAttribute("Foreground"))
                        {
                            ownerElement.SetAttribute("Foreground", propertyValue);
                        }
                        else if (string.Equals(propertyName, "Background", StringComparison.OrdinalIgnoreCase)
                            && !string.IsNullOrWhiteSpace(propertyValue)
                            && !ownerElement.HasAttribute("CellBackground"))
                        {
                            ownerElement.SetAttribute("CellBackground", propertyValue);
                        }
                        else if (string.Equals(propertyName, "TextAlignment", StringComparison.OrdinalIgnoreCase)
                            && !string.IsNullOrWhiteSpace(propertyValue)
                            && (isTextColumn || isDateTimeColumn || isACValueColumn)
                            && !ownerElement.HasAttribute("CellTextAlignment"))
                        {
                            ownerElement.SetAttribute("CellTextAlignment", propertyValue);
                        }
                        else if (string.Equals(propertyName, "FontWeight", StringComparison.OrdinalIgnoreCase)
                            && !string.IsNullOrWhiteSpace(propertyValue)
                            && !ownerElement.HasAttribute("FontWeight"))
                        {
                            ownerElement.SetAttribute("FontWeight", propertyValue);
                        }
                        else if (string.Equals(propertyName, "FontStyle", StringComparison.OrdinalIgnoreCase)
                            && !string.IsNullOrWhiteSpace(propertyValue)
                            && !ownerElement.HasAttribute("FontStyle"))
                        {
                            ownerElement.SetAttribute("FontStyle", propertyValue);
                        }
                        else if (string.Equals(propertyName, "FontSize", StringComparison.OrdinalIgnoreCase)
                            && !string.IsNullOrWhiteSpace(propertyValue)
                            && !ownerElement.HasAttribute("FontSize"))
                        {
                            ownerElement.SetAttribute("FontSize", propertyValue);
                        }
                    }

                    var triggers = controlTheme
                        .ChildNodes
                        .OfType<XmlElement>()
                        .FirstOrDefault(e => string.Equals(e.LocalName, "ControlTheme.Triggers", StringComparison.OrdinalIgnoreCase));

                    if (triggers != null)
                    {
                        foreach (var dataTrigger in triggers
                            .ChildNodes
                            .OfType<XmlElement>()
                            .Where(e => string.Equals(e.LocalName, "DataTrigger", StringComparison.OrdinalIgnoreCase)))
                        {
                            string triggerValue = dataTrigger.GetAttribute("Value");
                            if (!IsTrueLiteral(triggerValue))
                                continue;

                            string bindingMarkup = dataTrigger.GetAttribute("Binding");
                            string conditionPath = ExtractBindingPathFromMarkup(bindingMarkup);
                            if (string.IsNullOrWhiteSpace(conditionPath))
                                continue;

                            string trueColor = dataTrigger
                                .ChildNodes
                                .OfType<XmlElement>()
                                .Where(e => string.Equals(e.LocalName, "Setter", StringComparison.OrdinalIgnoreCase)
                                            && string.Equals(e.GetAttribute("Property"), "Foreground", StringComparison.OrdinalIgnoreCase))
                                .Select(e => e.GetAttribute("Value"))
                                .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

                            string trueBackgroundColor = dataTrigger
                                .ChildNodes
                                .OfType<XmlElement>()
                                .Where(e => string.Equals(e.LocalName, "Setter", StringComparison.OrdinalIgnoreCase)
                                            && string.Equals(e.GetAttribute("Property"), "Background", StringComparison.OrdinalIgnoreCase))
                                .Select(e => e.GetAttribute("Value"))
                                .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

                            if (string.IsNullOrWhiteSpace(trueColor) && string.IsNullOrWhiteSpace(trueBackgroundColor))
                                continue;

                            if (!ownerElement.HasAttribute("ConditionalForegroundPath") && !string.IsNullOrWhiteSpace(trueColor))
                                ownerElement.SetAttribute("ConditionalForegroundPath", conditionPath);

                            if (!ownerElement.HasAttribute("ConditionalForegroundTrueColor") && !string.IsNullOrWhiteSpace(trueColor))
                                ownerElement.SetAttribute("ConditionalForegroundTrueColor", trueColor);

                            if (!ownerElement.HasAttribute("ConditionalForegroundFalseColor")
                                && !string.IsNullOrWhiteSpace(trueColor)
                                && ownerElement.HasAttribute("Foreground"))
                            {
                                ownerElement.SetAttribute("ConditionalForegroundFalseColor", ownerElement.GetAttribute("Foreground"));
                            }

                            if (!ownerElement.HasAttribute("ConditionalBackgroundPath") && !string.IsNullOrWhiteSpace(trueBackgroundColor))
                                ownerElement.SetAttribute("ConditionalBackgroundPath", conditionPath);

                            if (!ownerElement.HasAttribute("ConditionalBackgroundTrueColor") && !string.IsNullOrWhiteSpace(trueBackgroundColor))
                                ownerElement.SetAttribute("ConditionalBackgroundTrueColor", trueBackgroundColor);

                            if (!ownerElement.HasAttribute("ConditionalBackgroundFalseColor")
                                && !string.IsNullOrWhiteSpace(trueBackgroundColor)
                                && ownerElement.HasAttribute("CellBackground"))
                            {
                                ownerElement.SetAttribute("ConditionalBackgroundFalseColor", ownerElement.GetAttribute("CellBackground"));
                            }

                            break;
                        }
                    }

                    ownerElement.RemoveChild(styleElement);
                }

                return doc.OuterXml;
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        private static string ExtractBindingPathFromMarkup(string bindingMarkup)
        {
            if (string.IsNullOrWhiteSpace(bindingMarkup))
                return null;

            var parsed = ParseMarkupExtension(bindingMarkup);
            if (parsed != null)
            {
                if (parsed.Properties.TryGetValue("Path", out string pathFromProperty)
                    && !string.IsNullOrWhiteSpace(pathFromProperty))
                {
                    return pathFromProperty;
                }
            }

            var positionalMatch = Regex.Match(
                bindingMarkup,
                @"^\{\s*(?:[a-zA-Z_][\w.]*)?Binding\s+(?<path>[^,}\s]+)",
                RegexOptions.IgnoreCase);

            if (positionalMatch.Success)
                return positionalMatch.Groups["path"].Value.Trim();

            return null;
        }

        private static bool IsEmptyRelativeTransformElement(XmlElement relativeTransformElement)
        {
            if (relativeTransformElement == null)
                return true;

            var childElements = relativeTransformElement.ChildNodes.OfType<XmlElement>().ToList();
            if (childElements.Count == 0)
                return true;

            if (childElements.Count == 1 &&
                string.Equals(childElements[0].LocalName, "TransformGroup", StringComparison.OrdinalIgnoreCase))
            {
                return !childElements[0].ChildNodes.OfType<XmlElement>().Any();
            }

            return false;
        }

        /// <summary>
        /// Converts WPF *.LayoutTransform property elements to Avalonia LayoutTransformControl wrappers.
        /// WPF: &lt;TextBlock&gt;&lt;TextBlock.LayoutTransform&gt;&lt;RotateTransform/&gt;&lt;/TextBlock.LayoutTransform&gt;&lt;/TextBlock&gt;
        /// Avalonia: &lt;LayoutTransformControl&gt;&lt;LayoutTransformControl.LayoutTransform&gt;&lt;RotateTransform/&gt;&lt;/LayoutTransformControl.LayoutTransform&gt;&lt;TextBlock&gt;&lt;/TextBlock&gt;&lt;/LayoutTransformControl&gt;
        /// Layout attached properties (Grid.*, Canvas.*, etc.) are moved from the owner to the wrapper.
        /// </summary>
        private static string ConvertLayoutTransformToLayoutTransformControl(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                // Find all elements with .LayoutTransform property elements
                var layoutTransformElements = doc.SelectNodes("//*[contains(local-name(), '.LayoutTransform')]");
                if (layoutTransformElements == null || layoutTransformElements.Count == 0)
                    return xaml;

                string xamlNs = GetDefaultXamlNamespace(doc);

                // Process from the end to avoid index issues when modifying the DOM
                var layoutTransformList = layoutTransformElements.OfType<XmlNode>().OfType<XmlElement>().ToList();

                foreach (var layoutTransformElement in layoutTransformList)
                {
                    // Skip if the element has already been processed or removed from the DOM
                    if (layoutTransformElement.ParentNode == null)
                        continue;

                    if (!layoutTransformElement.LocalName.EndsWith(".LayoutTransform", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var ownerElement = layoutTransformElement.ParentNode as XmlElement;
                    if (ownerElement == null)
                        continue;

                    // Check if this element has already been wrapped (parent is already a LayoutTransformControl)
                    var grandParent = ownerElement.ParentNode as XmlElement;
                    if (grandParent != null &&
                        string.Equals(grandParent.LocalName, "LayoutTransformControl", StringComparison.OrdinalIgnoreCase))
                        continue;

                    // Create the LayoutTransformControl wrapper
                    var wrapper = doc.CreateElement("LayoutTransformControl", xamlNs);

                    // Layout panel attached properties to move from owner to wrapper
                    var layoutAttachedProperties = new[]
                    {
                        "Grid.Row", "Grid.RowSpan", "Grid.Column", "Grid.ColumnSpan",
                        "Canvas.Left", "Canvas.Top", "Canvas.Right", "Canvas.Bottom",
                        "Dock.Dock"
                    };

                    // Presentation properties to move from owner to wrapper
                    var presentationProperties = new[]
                    {
                        "HorizontalAlignment", "VerticalAlignment",
                        "HorizontalContentAlignment", "VerticalContentAlignment",
                        "Margin", "Panel.ZIndex"
                    };

                    bool hasLayoutProperty = false;

                    // Move layout attached properties to the wrapper
                    foreach (var propertyName in layoutAttachedProperties)
                    {
                        if (ownerElement.HasAttribute(propertyName))
                        {
                            wrapper.SetAttribute(propertyName, ownerElement.GetAttribute(propertyName));
                            hasLayoutProperty = true;
                        }
                    }

                    // Move presentation properties to the wrapper
                    foreach (var propertyName in presentationProperties)
                    {
                        if (ownerElement.HasAttribute(propertyName))
                        {
                            wrapper.SetAttribute(propertyName, ownerElement.GetAttribute(propertyName));
                            hasLayoutProperty = true;
                        }
                    }

                    // Clone the owner element (without the layout/presentation attributes that were moved)
                    var clonedOwner = (XmlElement)ownerElement.CloneNode(true);
                    if (hasLayoutProperty)
                    {
                        // Remove the moved attributes from the cloned owner
                        foreach (var propertyName in layoutAttachedProperties.Concat(presentationProperties))
                        {
                            clonedOwner.RemoveAttribute(propertyName);
                        }
                    }

                    // Remove the original *.LayoutTransform child from the cloned owner
                    foreach (var child in clonedOwner.ChildNodes.OfType<XmlElement>().ToList())
                    {
                        if (child.LocalName.EndsWith(".LayoutTransform", StringComparison.OrdinalIgnoreCase))
                        {
                            clonedOwner.RemoveChild(child);
                        }
                    }

                    // Create the new LayoutTransformControl.LayoutTransform property element
                    var newLayoutTransformElement = doc.CreateElement("LayoutTransformControl.LayoutTransform", xamlNs);
                    foreach (XmlAttribute attr in layoutTransformElement.Attributes)
                    {
                        newLayoutTransformElement.SetAttribute(attr.LocalName, attr.Value);
                    }
                    foreach (XmlNode child in layoutTransformElement.ChildNodes)
                    {
                        newLayoutTransformElement.AppendChild(doc.ImportNode(child, true));
                    }

                    // Build the wrapper: append cloned owner first, then the LayoutTransform property element
                    wrapper.AppendChild(clonedOwner);
                    wrapper.AppendChild(newLayoutTransformElement);

                    // Replace the original owner with the wrapper in the DOM
                    ownerElement.ParentNode?.ReplaceChild(wrapper, ownerElement);
                }

                return doc.OuterXml;
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        /// <summary>
        /// Removes CenterX and CenterY attributes from ScaleTransform elements.
        /// WPF ScaleTransform supports CenterX/CenterY, but Avalonia ScaleTransform does not.
        /// </summary>
        private static string RemoveScaleTransformCenterProperties(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                var scaleTransforms = doc.SelectNodes("//*[local-name()='ScaleTransform']");
                if (scaleTransforms == null || scaleTransforms.Count == 0)
                    return xaml;

                foreach (var element in scaleTransforms.OfType<XmlNode>().OfType<XmlElement>())
                {
                    element.RemoveAttribute("CenterX");
                    element.RemoveAttribute("CenterY");
                }

                return doc.OuterXml;
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        /// <summary>
        /// Adds MaxHeight to VBDockingManager elements that are placed inside containers
        /// offering infinite measure space (ScrollViewer/VBScrollViewer, DockPanel/VBDockPanel).
        /// The Avalonia Dock ProportionalStackPanel throws
        /// "Proportional StackPanel cannot be inside a control that offers infinite space."
        /// when measured with an infinite constraint.
        /// </summary>
        private static string ConstrainDockingManagerInInfiniteContainers(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                var dockingManagers = doc.SelectNodes(
                    "//*[local-name() = 'DockingManager' or local-name() = 'VBDockingManager']");
                if (dockingManagers == null || dockingManagers.Count == 0)
                    return xaml;

                bool modified = false;

                foreach (var dockingManager in dockingManagers.OfType<XmlNode>().OfType<XmlElement>())
                {
                    // Skip if a height constraint is already present.
                    if (dockingManager.HasAttribute("MaxHeight") ||
                        dockingManager.HasAttribute("Height"))
                        continue;

                    // Walk up the ancestors looking for containers that measure children
                    // with infinite space in at least one dimension.
                    bool insideInfiniteContainer = false;
                    for (var ancestor = dockingManager.ParentNode as XmlElement; ancestor != null; ancestor = ancestor.ParentNode as XmlElement)
                    {
                        string localName = ancestor.LocalName;
                        if (string.Equals(localName, "ScrollViewer", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(localName, "VBScrollViewer", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(localName, "DockPanel", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(localName, "VBDockPanel", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(localName, "Grid", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(localName, "VBGrid", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(localName, "StackPanel", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(localName, "VBStackPanel", StringComparison.OrdinalIgnoreCase))
                        {
                            insideInfiniteContainer = true;
                            break;
                        }
                    }

                    if (!insideInfiniteContainer)
                        continue;

                    dockingManager.SetAttribute("MaxHeight", "2000");
                    modified = true;
                }

                return modified ? doc.OuterXml : xaml;
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        private static string ConvertResourceDictionarySourceToResourceInclude(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                string xamlNs = GetDefaultXamlNamespace(doc);
                if (string.IsNullOrEmpty(xamlNs))
                    return xaml;

                bool modified = false;

                // Shared.xaml is a WPF-only dictionary. Remove both already-converted
                // ResourceInclude elements and any remaining WPF source dictionaries
                // regardless of where the reference appears in the layout.
                var obsoleteIncludes = doc
                    .SelectNodes("//*[local-name()='ResourceInclude']")?
                    .OfType<XmlNode>()
                    .OfType<XmlElement>()
                    .Where(element => IsSupersededWpfSharedResource(element.GetAttribute("Source")))
                    .ToList();
                if (obsoleteIncludes != null)
                {
                    foreach (var obsoleteInclude in obsoleteIncludes)
                    {
                        obsoleteInclude.ParentNode?.RemoveChild(obsoleteInclude);
                        modified = true;
                    }
                }

                var obsoleteSourceDictionaries = doc
                    .SelectNodes("//*[local-name()='ResourceDictionary' and @Source]")?
                    .OfType<XmlNode>()
                    .OfType<XmlElement>()
                    .Where(element => IsSupersededWpfSharedResource(element.GetAttribute("Source")))
                    .ToList();
                if (obsoleteSourceDictionaries != null)
                {
                    foreach (var obsoleteSourceDictionary in obsoleteSourceDictionaries)
                    {
                        obsoleteSourceDictionary.ParentNode?.RemoveChild(obsoleteSourceDictionary);
                        modified = true;
                    }
                }

                var resourcesNodes = doc.SelectNodes("//*[contains(local-name(), '.Resources')]");
                if (resourcesNodes == null || resourcesNodes.Count == 0)
                    return modified ? doc.OuterXml : xaml;

                foreach (var resourcesElement in resourcesNodes.OfType<XmlNode>().OfType<XmlElement>())
                {
                    if (!resourcesElement.LocalName.EndsWith(".Resources", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var sourceDictionaries = resourcesElement
                        .ChildNodes
                        .OfType<XmlElement>()
                        .Where(e => string.Equals(e.LocalName, "ResourceDictionary", StringComparison.OrdinalIgnoreCase)
                                    && e.HasAttribute("Source"))
                        .ToList();

                    var includeSources = new List<string>();
                    foreach (var sourceDictionary in sourceDictionaries)
                    {
                        string source = sourceDictionary.GetAttribute("Source");
                        if (IsSupersededWpfSharedResource(source))
                        {
                            resourcesElement.RemoveChild(sourceDictionary);
                            continue;
                        }

                        string avaresSource = ConvertWpfResourceSourceToAvares(source);
                        if (!string.IsNullOrWhiteSpace(avaresSource))
                        {
                            includeSources.Add(avaresSource);
                        }

                        resourcesElement.RemoveChild(sourceDictionary);
                    }

                    if (includeSources.Count > 0)
                    {
                        var targetDictionary = resourcesElement
                            .ChildNodes
                            .OfType<XmlElement>()
                            .FirstOrDefault(e => string.Equals(e.LocalName, "ResourceDictionary", StringComparison.OrdinalIgnoreCase));

                        if (targetDictionary == null)
                        {
                            targetDictionary = doc.CreateElement("ResourceDictionary", xamlNs);
                            resourcesElement.AppendChild(targetDictionary);
                        }

                        var mergedDictionaries = targetDictionary
                            .ChildNodes
                            .OfType<XmlElement>()
                            .FirstOrDefault(e => string.Equals(e.LocalName, "ResourceDictionary.MergedDictionaries", StringComparison.OrdinalIgnoreCase));

                        if (mergedDictionaries == null)
                        {
                            mergedDictionaries = doc.CreateElement("ResourceDictionary.MergedDictionaries", xamlNs);
                            targetDictionary.AppendChild(mergedDictionaries);
                        }

                        var existingSources = new HashSet<string>(
                            mergedDictionaries
                                .ChildNodes
                                .OfType<XmlElement>()
                                .Where(e => string.Equals(e.LocalName, "ResourceInclude", StringComparison.OrdinalIgnoreCase))
                                .Select(e => e.GetAttribute("Source"))
                                .Where(s => !string.IsNullOrWhiteSpace(s)),
                            StringComparer.OrdinalIgnoreCase);

                        foreach (string source in includeSources)
                        {
                            if (existingSources.Contains(source))
                                continue;

                            var resourceInclude = doc.CreateElement("ResourceInclude", xamlNs);
                            resourceInclude.SetAttribute("Source", source);
                            mergedDictionaries.AppendChild(resourceInclude);
                            existingSources.Add(source);
                        }
                    }

                    // Handle nested WPF dictionaries inside existing MergedDictionaries blocks:
                    // <ResourceDictionary Source="..." /> -> <ResourceInclude Source="avares://..." />
                    var mergedDictionariesNodes = resourcesElement.SelectNodes(".//*[local-name()='ResourceDictionary.MergedDictionaries']");
                    if (mergedDictionariesNodes == null)
                        continue;

                    foreach (var mergedDictionariesNode in mergedDictionariesNodes.OfType<XmlNode>().OfType<XmlElement>())
                    {
                        var nestedSourceDictionaries = mergedDictionariesNode
                            .ChildNodes
                            .OfType<XmlElement>()
                            .Where(e => string.Equals(e.LocalName, "ResourceDictionary", StringComparison.OrdinalIgnoreCase)
                                        && e.HasAttribute("Source"))
                            .ToList();

                        if (nestedSourceDictionaries.Count == 0)
                            continue;

                        var nestedExistingSources = new HashSet<string>(
                            mergedDictionariesNode
                                .ChildNodes
                                .OfType<XmlElement>()
                                .Where(e => string.Equals(e.LocalName, "ResourceInclude", StringComparison.OrdinalIgnoreCase))
                                .Select(e => e.GetAttribute("Source"))
                                .Where(s => !string.IsNullOrWhiteSpace(s)),
                            StringComparer.OrdinalIgnoreCase);

                        foreach (var nestedSourceDictionary in nestedSourceDictionaries)
                        {
                            string source = nestedSourceDictionary.GetAttribute("Source");
                            if (IsSupersededWpfSharedResource(source))
                            {
                                mergedDictionariesNode.RemoveChild(nestedSourceDictionary);
                                continue;
                            }

                            string avaresSource = ConvertWpfResourceSourceToAvares(source);
                            if (string.IsNullOrWhiteSpace(avaresSource))
                                continue;

                            if (!nestedExistingSources.Contains(avaresSource))
                            {
                                var resourceInclude = doc.CreateElement("ResourceInclude", xamlNs);
                                resourceInclude.SetAttribute("Source", avaresSource);
                                mergedDictionariesNode.AppendChild(resourceInclude);
                                nestedExistingSources.Add(avaresSource);
                            }

                            mergedDictionariesNode.RemoveChild(nestedSourceDictionary);
                        }
                    }
                }

                return doc.OuterXml;
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        private static bool IsSupersededWpfSharedResource(string source)
        {
            if (string.IsNullOrWhiteSpace(source))
                return false;

            string normalized = source.Trim().Replace('\\', '/');
            return normalized.IndexOf("gip.core.layoutengine;component/controls/shared.xaml", StringComparison.OrdinalIgnoreCase) >= 0
                || normalized.IndexOf("avares://gip.core.layoutengine.avui/controls/shared.axaml", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string ConvertAssemblyResourceAttributes(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                bool modified = false;

                // 1) AssemblyResource as a real XML attribute (rare).
                var elements = doc.SelectNodes("//*[@AssemblyResource]");
                if (elements != null)
                {
                    foreach (var element in elements.OfType<XmlNode>().OfType<XmlElement>())
                    {
                        string source = element.GetAttribute("AssemblyResource");
                        string avaresSource = ConvertWpfResourceSourceToAvares(source);
                        if (!string.IsNullOrWhiteSpace(avaresSource))
                        {
                            element.SetAttribute("AssemblyResource", avaresSource);
                            modified = true;
                        }
                    }
                }

                // 2) AssemblyResource inside markup extension strings, e.g.:
                //    Theme="{vb:VBStaticResource AssemblyResource=/gip.core.layoutengine;Component/Controls/.../Find.xaml, AssemblyResourceKey=IconFindStyleGip}"
                // The value runs until the next whitespace, comma or closing brace.
                string result = Regex.Replace(
                    doc.OuterXml,
                    "AssemblyResource=(?<source>[^\"'\\s,}]+)",
                    m =>
                    {
                        string source = m.Groups["source"].Value;
                        string avaresSource = ConvertWpfResourceSourceToAvares(source);
                        if (string.IsNullOrWhiteSpace(avaresSource))
                            return m.Value;
                        modified = true;
                        return "AssemblyResource=" + avaresSource;
                    });

                return modified ? result : xaml;
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        private static string ConvertWpfResourceSourceToAvares(string source)
        {
            if (string.IsNullOrWhiteSpace(source))
                return null;

            string normalized = source.Trim().Replace('\\', '/');
            if (normalized.StartsWith("avares://", StringComparison.OrdinalIgnoreCase))
            {
                return NormalizeAvaresExtension(normalized);
            }

            const string packPrefix = "pack://application:,,,/";
            if (normalized.StartsWith(packPrefix, StringComparison.OrdinalIgnoreCase))
            {
                normalized = normalized.Substring(packPrefix.Length);
            }

            if (normalized.StartsWith("/", StringComparison.Ordinal))
            {
                normalized = normalized.Substring(1);
            }

            int componentIndex = normalized.IndexOf(";component/", StringComparison.OrdinalIgnoreCase);
            if (componentIndex <= 0)
                return null;

            string assemblyName = normalized.Substring(0, componentIndex);
            string path = normalized.Substring(componentIndex + ";component/".Length).TrimStart('/');

            if (string.IsNullOrWhiteSpace(assemblyName) || string.IsNullOrWhiteSpace(path))
                return null;

            if (!assemblyName.EndsWith(".avui", StringComparison.OrdinalIgnoreCase))
            {
                assemblyName += ".avui";
            }

            if (path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
            {
                path = path.Substring(0, path.Length - ".xaml".Length) + ".axaml";
            }

            return $"avares://{assemblyName}/{path}";
        }

        /// <summary>
        /// Converts WPF-style resource URIs in Source attributes (e.g.
        /// "/gip.core.layoutengine;Component/Images/alarmChild.png") to Avalonia avares:// URIs
        /// (e.g. "avares://gip.core.layoutengine.avui/Images/alarmChild.png").
        /// Bindings and markup extensions are left untouched.
        /// </summary>
        private static string ConvertSourceAttributesToAvares(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                bool modified = false;
                var sourceAttributes = doc.SelectNodes("//@Source");
                if (sourceAttributes != null)
                {
                    foreach (var attr in sourceAttributes.OfType<XmlNode>().OfType<XmlAttribute>())
                    {
                        string source = attr.Value;
                        // Skip bindings/markup extensions - only plain URIs are converted.
                        if (string.IsNullOrWhiteSpace(source) || source.TrimStart().StartsWith("{"))
                            continue;

                        string avaresSource = ConvertWpfResourceSourceToAvares(source);
                        if (!string.IsNullOrWhiteSpace(avaresSource) &&
                            !string.Equals(avaresSource, source, StringComparison.Ordinal))
                        {
                            attr.Value = avaresSource;
                            modified = true;
                        }
                    }
                }

                return modified ? doc.OuterXml : xaml;
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        private static string NormalizeAvaresExtension(string avaresUri)
        {
            if (string.IsNullOrWhiteSpace(avaresUri))
                return avaresUri;

            if (avaresUri.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
            {
                return avaresUri.Substring(0, avaresUri.Length - ".xaml".Length) + ".axaml";
            }

            return avaresUri;
        }

        private static string RemovePrefixedVBBindingParameterNames(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            try
            {
                // Match {vb:VBBinding ...} and keep nested single-level braces in arguments.
                return Regex.Replace(
                    xaml,
                    @"\{vb:VBBinding(?<body>(?:[^{}]|\{[^{}]*\})*)\}",
                    m =>
                    {
                        string body = m.Groups["body"].Value;
                        if (string.IsNullOrEmpty(body))
                            return m.Value;

                        // Remove namespace prefixes from argument names only:
                        // " vb:VBContent=..." -> " VBContent=..."
                        string normalizedBody = Regex.Replace(
                            body,
                            @"(^|[\s,])(?:[a-zA-Z_][\w.]*)\:([a-zA-Z_][\w.]*)\s*=",
                            "$1$2=",
                            RegexOptions.Singleline);

                        return "{vb:VBBinding" + normalizedBody + "}";
                    },
                    RegexOptions.Singleline | RegexOptions.IgnoreCase);
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        private static void ConvertPercentAttribute(XmlElement element, string attributeName)
        {
            if (element == null || string.IsNullOrWhiteSpace(attributeName) || !element.HasAttribute(attributeName))
                return;

            var raw = element.GetAttribute(attributeName);
            var converted = ConvertNumericValueToPercent(raw);
            if (!string.IsNullOrWhiteSpace(converted))
            {
                element.SetAttribute(attributeName, converted);
            }
        }

        private static void ConvertPercentPointAttribute(XmlElement element, string attributeName)
        {
            if (element == null || string.IsNullOrWhiteSpace(attributeName) || !element.HasAttribute(attributeName))
                return;

            var raw = element.GetAttribute(attributeName);
            if (string.IsNullOrWhiteSpace(raw))
                return;

            var parts = raw.Split(',');
            if (parts.Length != 2)
                return;

            var x = ConvertNumericValueToPercent(parts[0]);
            var y = ConvertNumericValueToPercent(parts[1]);
            if (string.IsNullOrWhiteSpace(x) || string.IsNullOrWhiteSpace(y))
                return;

            element.SetAttribute(attributeName, $"{x},{y}");
        }

        private static string ConvertNumericValueToPercent(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            string text = raw.Trim();
            if (text.EndsWith("%", StringComparison.Ordinal))
                return text;

            if (!double.TryParse(text, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var value))
                return null;

            // WPF commonly stores these values as 0..1; Avalonia expects percent.
            // If the value already appears to be a percent number (e.g. 50), keep the magnitude.
            double percent = value <= 1d ? value * 100d : value;
            int rounded = (int)Math.Round(percent);
            return $"{rounded}%";
        }

        private static string ConvertLineCoordinatesToStartEndPoint(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                var lineNodes = doc.SelectNodes("//*[local-name()='Line']");
                if (lineNodes == null || lineNodes.Count == 0)
                    return xaml;

                foreach (var line in lineNodes.OfType<XmlNode>().OfType<XmlElement>())
                {
                    var x1 = line.GetAttribute("X1");
                    var y1 = line.GetAttribute("Y1");
                    var x2 = line.GetAttribute("X2");
                    var y2 = line.GetAttribute("Y2");

                    if (!line.HasAttribute("StartPoint") && line.HasAttribute("X1") && line.HasAttribute("Y1"))
                    {
                        SetConvertedLinePoint(line, "StartPoint", x1, y1);
                    }

                    if (!line.HasAttribute("EndPoint") && line.HasAttribute("X2") && line.HasAttribute("Y2"))
                    {
                        SetConvertedLinePoint(line, "EndPoint", x2, y2);
                    }

                    RepairConvertedLinePoint(line, "StartPoint");
                    RepairConvertedLinePoint(line, "EndPoint");

                    // Remove obsolete WPF line coordinate attributes after conversion.
                    line.RemoveAttribute("X1");
                    line.RemoveAttribute("Y1");
                    line.RemoveAttribute("X2");
                    line.RemoveAttribute("Y2");
                }

                return doc.OuterXml;
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        private static void SetConvertedLinePoint(XmlElement line, string propertyName, string x, string y)
        {
            string pointBinding = CreateSingleCoordinatePointBinding(x, y);
            if (pointBinding != null)
            {
                line.SetAttribute(propertyName, pointBinding);
                return;
            }

            if (IsBindingMarkupExtension(x) || IsBindingMarkupExtension(y))
            {
                CreatePointMultiBinding(line, propertyName, x, y);
                return;
            }

            line.SetAttribute(propertyName, $"{x},{y}");
        }

        private static void RepairConvertedLinePoint(XmlElement line, string propertyName)
        {
            string value = line.GetAttribute(propertyName);
            if (string.IsNullOrWhiteSpace(value))
                return;

            if (TryNormalizePercentLinePoint(value, out string normalized))
            {
                line.SetAttribute(propertyName, normalized);
                value = normalized;
            }

            if (TrySplitMarkupExtensionAndLiteral(value, out string binding, out string fixedX, out string fixedY))
            {
                line.RemoveAttribute(propertyName);
                if (fixedX != null)
                    line.SetAttribute(propertyName, AddPointConverter(binding, "FixedX", fixedX));
                else
                    line.SetAttribute(propertyName, AddPointConverter(binding, "FixedY", fixedY));
            }
        }

        private static string CreateSingleCoordinatePointBinding(string x, string y)
        {
            if (IsBindingMarkupExtension(x) && !IsBindingMarkupExtension(y))
                return AddPointConverter(x, "FixedY", y);
            if (!IsBindingMarkupExtension(x) && IsBindingMarkupExtension(y))
                return AddPointConverter(y, "FixedX", x);
            return null;
        }

        private static bool IsBindingMarkupExtension(string value)
        {
            string trimmed = value?.Trim();
            if (string.IsNullOrEmpty(trimmed)
                || !trimmed.StartsWith("{", StringComparison.Ordinal)
                || !trimmed.EndsWith("}", StringComparison.Ordinal))
            {
                return false;
            }

            string inner = trimmed.Substring(1, trimmed.Length - 2).TrimStart();
            int separator = inner.IndexOfAny(new[] { ' ', '\t', '\r', '\n' });
            string extensionName = separator < 0 ? inner : inner.Substring(0, separator);
            return string.Equals(extensionName, "Binding", StringComparison.OrdinalIgnoreCase)
                || extensionName.EndsWith(":Binding", StringComparison.OrdinalIgnoreCase)
                || string.Equals(extensionName, "VBBinding", StringComparison.OrdinalIgnoreCase)
                || extensionName.EndsWith(":VBBinding", StringComparison.OrdinalIgnoreCase);
        }

        private static string AddPointConverter(string binding, string fixedCoordinate, string fixedValue)
        {
            string trimmed = binding.Trim();
            if (!IsBindingMarkupExtension(trimmed))
                return binding;

            return trimmed.Insert(
                trimmed.Length - 1,
                $", Converter={{vb:ConverterPoint {fixedCoordinate}={EscapeMarkupExtensionValue(fixedValue)}}}");
        }

        private static bool TryNormalizePercentLinePoint(string value, out string normalized)
        {
            normalized = null;
            string[] coordinates = value.Split(',');
            if (coordinates.Length != 2
                || !coordinates[0].Trim().EndsWith("%", StringComparison.Ordinal)
                || !coordinates[1].Trim().EndsWith("%", StringComparison.Ordinal))
            {
                return false;
            }

            string x = NormalizePercentLineCoordinate(coordinates[0]);
            string y = NormalizePercentLineCoordinate(coordinates[1]);
            if (x == null || y == null)
                return false;

            normalized = x + "," + y;
            return true;
        }

        private static string NormalizePercentLineCoordinate(string value)
        {
            string number = value.Trim().TrimEnd('%');
            if (!double.TryParse(
                number,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out double coordinate))
            {
                return null;
            }

            return (coordinate / 100d).ToString(
                "0.###",
                System.Globalization.CultureInfo.InvariantCulture);
        }

        private static bool TrySplitMarkupExtensionAndLiteral(
            string value,
            out string binding,
            out string fixedX,
            out string fixedY)
        {
            binding = null;
            fixedX = null;
            fixedY = null;
            int end = FindOuterMarkupExtensionEnd(value);
            if (end < 0)
                return false;

            string prefix = value.Substring(0, end + 1).Trim();
            string suffix = value.Substring(end + 1).Trim();
            if (IsBindingMarkupExtension(prefix) && suffix.StartsWith(",", StringComparison.Ordinal))
            {
                binding = prefix;
                fixedY = suffix.Substring(1).Trim();
                return fixedY.Length > 0;
            }

            int comma = value.IndexOf(',');
            if (comma > 0 && comma < value.Length - 1)
            {
                string possibleX = value.Substring(0, comma).Trim();
                string possibleBinding = value.Substring(comma + 1).Trim();
                if (!possibleX.StartsWith("{", StringComparison.Ordinal) && IsBindingMarkupExtension(possibleBinding))
                {
                    binding = possibleBinding;
                    fixedX = possibleX;
                    return true;
                }
            }

            return false;
        }

        private static int FindOuterMarkupExtensionEnd(string value)
        {
            if (string.IsNullOrEmpty(value))
                return -1;

            int start = value.IndexOf('{');
            if (start < 0)
                return -1;

            int depth = 0;
            bool inString = false;
            char quote = '\0';
            for (int i = start; i < value.Length; i++)
            {
                char current = value[i];
                if (inString)
                {
                    if (current == quote && (i == 0 || value[i - 1] != '\\'))
                        inString = false;
                    continue;
                }

                if (current == '\'' || current == '"')
                {
                    inString = true;
                    quote = current;
                }
                else if (current == '{')
                {
                    depth++;
                }
                else if (current == '}' && --depth == 0)
                {
                    return i;
                }
            }

            return -1;
        }

        private static void CreatePointMultiBinding(XmlElement line, string propertyName, string x, string y)
        {
            XmlDocument doc = line.OwnerDocument;
            XmlElement pointProperty = doc.CreateElement($"{line.LocalName}.{propertyName}", line.NamespaceURI);
            XmlElement multiBinding = doc.CreateElement("MultiBinding", line.GetNamespaceOfPrefix(string.Empty) == null
                ? line.NamespaceURI
                : line.NamespaceURI);
            multiBinding.SetAttribute("Converter", "{vb:ConverterPoint}");
            AppendPointBinding(multiBinding, x);
            AppendPointBinding(multiBinding, y);
            pointProperty.AppendChild(multiBinding);
            line.AppendChild(pointProperty);
        }

        private static void AppendPointBinding(XmlElement multiBinding, string value)
        {
            XmlDocument doc = multiBinding.OwnerDocument;
            XmlElement binding;
            string trimmed = value?.Trim();
            if (TryParseBindingMarkupExtension(trimmed, out string extensionName, out List<KeyValuePair<string, string>> arguments))
            {
                if (extensionName.Contains(':'))
                {
                    string prefix = extensionName.Substring(0, extensionName.IndexOf(':'));
                    binding = doc.CreateElement(prefix, extensionName.Substring(extensionName.IndexOf(':') + 1), multiBinding.GetNamespaceOfPrefix(prefix));
                }
                else
                {
                    binding = doc.CreateElement(extensionName, multiBinding.NamespaceURI);
                }

                foreach (var argument in arguments)
                    binding.SetAttribute(argument.Key, argument.Value);
            }
            else
            {
                binding = doc.CreateElement("Binding", multiBinding.NamespaceURI);
                binding.SetAttribute("Source", trimmed ?? string.Empty);
            }

            multiBinding.AppendChild(binding);
        }

        private static bool TryParseBindingMarkupExtension(
            string value,
            out string extensionName,
            out List<KeyValuePair<string, string>> arguments)
        {
            extensionName = null;
            arguments = new List<KeyValuePair<string, string>>();
            if (!IsBindingMarkupExtension(value))
                return false;

            string inner = value.Substring(1, value.Length - 2).Trim();
            int separator = inner.IndexOfAny(new[] { ' ', '\t', '\r', '\n' });
            extensionName = separator < 0 ? inner : inner.Substring(0, separator);
            string argText = separator < 0 ? string.Empty : inner.Substring(separator).Trim();

            foreach (string argument in SplitTopLevelMarkupArguments(argText))
            {
                int equals = argument.IndexOf('=');
                if (equals > 0)
                {
                    arguments.Add(new KeyValuePair<string, string>(
                        argument.Substring(0, equals).Trim(),
                        argument.Substring(equals + 1).Trim()));
                }
                else if (!string.IsNullOrWhiteSpace(argument) && arguments.Count == 0)
                {
                    arguments.Add(new KeyValuePair<string, string>("Path", argument.Trim()));
                }
            }

            return true;
        }

        private static IEnumerable<string> SplitTopLevelMarkupArguments(string text)
        {
            var result = new List<string>();
            int start = 0;
            int depth = 0;
            bool inString = false;
            char quote = '\0';
            for (int i = 0; i < text.Length; i++)
            {
                char current = text[i];
                if (inString)
                {
                    if (current == quote && (i == 0 || text[i - 1] != '\\'))
                        inString = false;
                }
                else if (current == '\'' || current == '"')
                {
                    inString = true;
                    quote = current;
                }
                else if (current == '{')
                {
                    depth++;
                }
                else if (current == '}')
                {
                    depth--;
                }
                else if (current == ',' && depth == 0)
                {
                    result.Add(text.Substring(start, i - start).Trim());
                    start = i + 1;
                }
            }
            result.Add(text.Substring(start).Trim());
            return result;
        }

        private static string EscapeMarkupExtensionValue(string value)
        {
            return value?.Replace("'", "\\'", StringComparison.Ordinal) ?? string.Empty;
        }

        private static string ConvertStrokeStartEndLineCapToStrokeLineCap(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                // Any element can derive from Shape, so inspect all elements for legacy attributes.
                var elements = doc.SelectNodes("//*");
                if (elements == null || elements.Count == 0)
                    return xaml;

                foreach (var element in elements.OfType<XmlNode>().OfType<XmlElement>())
                {
                    bool hasStart = element.HasAttribute("StrokeStartLineCap");
                    bool hasEnd = element.HasAttribute("StrokeEndLineCap");
                    if (!hasStart && !hasEnd)
                        continue;

                    // Keep existing StrokeLineCap if already present; otherwise map from legacy attributes.
                    if (!element.HasAttribute("StrokeLineCap"))
                    {
                        string start = element.GetAttribute("StrokeStartLineCap");
                        string end = element.GetAttribute("StrokeEndLineCap");

                        string mappedValue = !string.IsNullOrWhiteSpace(start) ? start : end;
                        if (!string.IsNullOrWhiteSpace(mappedValue))
                        {
                            element.SetAttribute("StrokeLineCap", mappedValue);
                        }
                    }

                    element.RemoveAttribute("StrokeStartLineCap");
                    element.RemoveAttribute("StrokeEndLineCap");
                }

                return doc.OuterXml;
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        /// <summary>
        /// Converts WPF InputScope / InputMethod.InputScope attributes to Avalonia's
        /// TextInputOptions.ContentType attached property.
        ///
        /// WPF:  &lt;vb:VBTextBox InputScope="CurrencyAmountAndSymbol" /&gt;
        /// Avalonia: &lt;vb:VBTextBox TextInputOptions.ContentType="Number"
        ///           xmlns:tio="using:Avalonia.Input.TextInput" /&gt;
        ///
        /// Converts WPF Panel.ZIndex to Avalonia ZIndex. In Avalonia, ZIndex is a direct
        /// property on Visual (not an attached property on Panel), so the attribute
        /// Panel.ZIndex="1" fails XAML compilation with "Unable to find suitable setter or
        /// adder for property ZIndex of type Avalonia.Visual", while plain ZIndex="1" works
        /// on any control. Handles both the attribute form and the property element form.
        /// </summary>
        private static string ConvertPanelZIndexToZIndex(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml) || xaml.IndexOf("ZIndex", StringComparison.OrdinalIgnoreCase) < 0)
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                if (doc.DocumentElement == null)
                    return xaml;

                bool modified = false;

                // Attribute form: Panel.ZIndex="1" -> ZIndex="1".
                // Note: when the Panel prefix is not declared via xmlns, .NET keeps the
                // whole "Panel.ZIndex" as the attribute's local name, so both shapes exist.
                foreach (var element in doc.SelectNodes("//*[@*[local-name()='ZIndex' or local-name()='Panel.ZIndex']]").OfType<XmlElement>().ToList())
                {
                    var zIndexAttr = element.Attributes.OfType<XmlAttribute>()
                        .FirstOrDefault(a => (string.Equals(a.LocalName, "ZIndex", StringComparison.OrdinalIgnoreCase) &&
                                              string.Equals(a.Prefix, "Panel", StringComparison.OrdinalIgnoreCase)) ||
                                             string.Equals(a.Name, "Panel.ZIndex", StringComparison.OrdinalIgnoreCase));
                    if (zIndexAttr == null)
                        continue;

                    if (!element.HasAttribute("ZIndex"))
                        element.SetAttribute("ZIndex", zIndexAttr.Value);
                    element.Attributes.Remove(zIndexAttr);
                    modified = true;
                }

                // Property element form: <Panel.ZIndex>1</Panel.ZIndex> -> <Visual.ZIndex>1</Visual.ZIndex>
                // (ZIndex is a direct property on Visual in Avalonia; the dotted owner prefix
                // must name the type that declares the property).
                foreach (var element in doc.SelectNodes("//*[local-name()='Panel.ZIndex']").OfType<XmlElement>().ToList())
                {
                    var parent = element.ParentNode as XmlElement;
                    if (parent == null)
                        continue;

                    string defaultNs = parent.GetNamespaceOfPrefix("");
                    // Empty prefix + dotted local name serializes as <Visual.ZIndex> and
                    // reuses the root's default xmlns (XamlX rejects xmlns on non-root elements).
                    var renamed = doc.CreateElement("", "Visual.ZIndex", defaultNs);
                    while (element.HasChildNodes)
                        renamed.AppendChild(element.FirstChild);
                    parent.ReplaceChild(renamed, element);
                    modified = true;
                }

                return modified ? doc.OuterXml : xaml;
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        /// <summary>
        /// Avalonia has no direct equivalent of WPF's fine-grained InputScopeName values
        /// (CurrencyAmountAndSymbol etc.) - the closest mapping is TextInputContentType:
        /// Number (numeric keypad incl. decimal separator and sign), Digits, Pin, Email,
        /// Url, Name, Password, Search, Alpha, Social, Normal.
        /// The xmlns:tio declaration is added to the element itself because the root
        /// element only declares the default Avalonia namespace and x:.
        /// </summary>
        private static string ConvertInputScopeToTextInputOptions(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml) || xaml.IndexOf("InputScope", StringComparison.OrdinalIgnoreCase) < 0)
                return xaml;

            try
            {
                var doc = new XmlDocument();
                doc.LoadXml(xaml);

                const string tioNs = "using:Avalonia.Input.TextInput";
                string tioPrefix = "tio";

                // XamlX only allows xmlns declarations on the ROOT element
                // ("xmlns declarations are only allowed on the root element to preserve memory"),
                // so the tio namespace must be declared on the root, not on the element using it.
                bool tioDeclared = false;
                if (doc.DocumentElement != null)
                {
                    if (doc.DocumentElement.GetAttribute("xmlns:" + tioPrefix) == tioNs)
                    {
                        tioDeclared = true;
                    }
                    else if (doc.DocumentElement.HasAttribute("xmlns:" + tioPrefix))
                    {
                        // Prefix is used for a different namespace - pick a free one.
                        for (int suffix = 2; suffix < 100 && !tioDeclared; suffix++)
                        {
                            string candidate = tioPrefix + suffix;
                            if (!doc.DocumentElement.HasAttribute("xmlns:" + candidate))
                            {
                                tioPrefix = candidate;
                                tioDeclared = true;
                            }
                        }
                    }
                    else
                    {
                        doc.DocumentElement.SetAttribute("xmlns:" + tioPrefix, tioNs);
                        tioDeclared = true;
                    }
                }

                if (!tioDeclared)
                    return xaml;

                var elements = doc.GetElementsByTagName("*");
                for (int i = elements.Count - 1; i >= 0; i--)
                {
                    if (elements[i] is not XmlElement element)
                        continue;

                    string scopeValue = null;
                    bool hasScope = false;

                    // Plain attribute: InputScope="..."
                    if (element.HasAttribute("InputScope"))
                    {
                        scopeValue = element.GetAttribute("InputScope");
                        element.RemoveAttribute("InputScope");
                        hasScope = true;
                    }

                    // Attached property element: <Control.InputMethod.InputScope>...</Control.InputMethod.InputScope>
                    foreach (var child in element.ChildNodes.OfType<XmlElement>().ToList())
                    {
                        if (!string.Equals(child.LocalName, "InputScope", StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (!string.Equals(child.NamespaceURI, "http://schemas.microsoft.com/winfx/2006/xaml/presentation", StringComparison.OrdinalIgnoreCase))
                            continue;

                        scopeValue = child.InnerText?.Trim();
                        element.RemoveChild(child);
                        hasScope = true;
                    }

                    if (!hasScope)
                        continue;

                    string contentType = MapInputScopeToContentType(scopeValue);
                    element.SetAttribute(tioPrefix + ":TextInputOptions.ContentType", contentType);
                }

                return FormatXaml(doc.OuterXml);
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        /// <summary>
        /// Removes WPF IsItemsHost attributes from panel elements.
        ///
        /// WPF:  &lt;StackPanel IsItemsHost="True" /&gt; (inside ItemsPanelTemplate or ControlTemplate)
        /// Avalonia: &lt;StackPanel /&gt;
        ///
        /// Avalonia's Panel.IsItemsHost property is internal; the runtime XAML compiler
        /// emits a call to its setter which fails with System.MethodAccessException
        /// ("Attempt by method 'Builder_..._XamlClosure...Build_1' to access method
        /// 'Avalonia.Controls.Panel.set_IsItemsHost(Boolean)' failed.").
        /// In Avalonia the panel declared in an ItemsPanelTemplate is the items host
        /// automatically, and inside a ControlTemplate the items are presented by an
        /// explicit &lt;ItemsPresenter/&gt; - so the attribute is simply dropped.
        /// </summary>
        private static string RemoveIsItemsHostAttributes(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml) || xaml.IndexOf("IsItemsHost", StringComparison.OrdinalIgnoreCase) < 0)
                return xaml;

            try
            {
                var doc = new XmlDocument();
                doc.LoadXml(xaml);

                var elements = doc.GetElementsByTagName("*");
                for (int i = elements.Count - 1; i >= 0; i--)
                {
                    if (elements[i] is not XmlElement element)
                        continue;

                    if (element.HasAttribute("IsItemsHost"))
                        element.RemoveAttribute("IsItemsHost");

                    // Also handle the attached-property element form:
                    // <StackPanel.Panel><Panel.IsItemsHost>True</Panel.IsItemsHost></StackPanel.Panel> is not
                    // a real WPF pattern, but <Control.IsItemsHost> property elements can occur in
                    // machine-generated XAML.
                    foreach (var child in element.ChildNodes.OfType<XmlElement>().ToList())
                    {
                        if (!string.Equals(child.LocalName, "IsItemsHost", StringComparison.OrdinalIgnoreCase))
                            continue;

                        element.RemoveChild(child);
                    }
                }

                return FormatXaml(doc.OuterXml);
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        /// <summary>
        /// WPF-only attributes that have no Avalonia equivalent and are simply dropped
        /// during conversion. Avalonia always renders with pixel snapping, so
        /// SnapsToDevicePixels has no counterpart; keeping it would abort the XAML load
        /// with "property SnapsToDevicePixels not found".
        /// </summary>
        private static readonly string[] WpfOnlyAttributes = new[]
        {
            "OverridesDefaultStyle",
            "SnapsToDevicePixels",
            "TextOptions.TextFormattingMode",
            "TextOptions.TextRenderingMode",
            "TextOptions.TextHintingMode",
            "RenderOptions.BitmapScalingMode",
            "RenderOptions.ClearTypeHint",
            "RenderOptions.EdgeMode",
            "IsManipulationEnabled",
            "FocusVisualStyle",
        };

        /// <summary>
        /// Removes WPF-only properties that have no Avalonia equivalent, including
        /// attributes, property elements, setters, and converted change actions.
        /// </summary>
        private static string RemoveWpfOnlyAttributes(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            if (!WpfOnlyAttributes.Any(a => xaml.IndexOf(a, StringComparison.OrdinalIgnoreCase) >= 0))
                return xaml;

            try
            {
                var doc = new XmlDocument();
                doc.LoadXml(xaml);

                var elements = doc.GetElementsByTagName("*");
                for (int i = elements.Count - 1; i >= 0; i--)
                {
                    if (elements[i] is not XmlElement element)
                        continue;

                    foreach (var attribute in element.Attributes.OfType<XmlAttribute>().ToList())
                    {
                        if (IsWpfOnlyPropertyName(attribute.Name))
                            element.RemoveAttribute(attribute.Name);
                    }

                    // Remove property-element forms like <Border.SnapsToDevicePixels>...</Border.SnapsToDevicePixels>
                    foreach (var child in element.ChildNodes.OfType<XmlElement>().ToList())
                    {
                        if (IsWpfOnlyPropertyName(child.LocalName))
                            element.RemoveChild(child);
                    }

                    bool isUnsupportedSetter = string.Equals(element.LocalName, "Setter", StringComparison.OrdinalIgnoreCase)
                        && IsWpfOnlyPropertyName(element.GetAttribute("Property"));
                    bool isUnsupportedAction = string.Equals(element.LocalName, "ChangePropertyAction", StringComparison.OrdinalIgnoreCase)
                        && IsWpfOnlyPropertyName(element.GetAttribute("PropertyName"));

                    if (isUnsupportedSetter || isUnsupportedAction)
                        element.ParentNode?.RemoveChild(element);
                }

                return FormatXaml(doc.OuterXml);
            }
            catch
            {
                // Keep conversion resilient: if this pass fails, return the original text.
                return xaml;
            }
        }

        private static bool IsWpfOnlyPropertyName(string propertyName)
        {
            if (string.IsNullOrWhiteSpace(propertyName))
                return false;

            return WpfOnlyAttributes.Any(attributeName =>
                string.Equals(propertyName, attributeName, StringComparison.OrdinalIgnoreCase)
                || propertyName.EndsWith("." + attributeName, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Maps a WPF InputScopeName value (or free text) to the closest Avalonia
        /// TextInputContentType value.
        /// </summary>
        private static string MapInputScopeToContentType(string inputScope)
        {
            if (string.IsNullOrWhiteSpace(inputScope))
                return "Normal";

            string normalized = inputScope.Trim();

            // Strip an optional attached-property prefix like "InputMethod.InputScope" or "TextBox.InputScope"
            int lastDot = normalized.LastIndexOf('.');
            if (lastDot >= 0)
                normalized = normalized.Substring(lastDot + 1);

            switch (normalized.ToLowerInvariant())
            {
                case "currencyamountandsymbol":
                case "currencyamount":
                case "number":
                case "numberfullwidth":
                case "defaultnumbers":
                case "percent":
                    return "Number";
                case "digits":
                case "numberic":
                case "numeric":
                case "telephonelocalnumber":
                case "telephonenumber":
                case "telephonenumbers":
                    return "Digits";
                case "password":
                case "digitspassword":
                    return "Password";
                case "emailnameoraddress":
                case "emailsmtpaddress":
                case "emailusername":
                    return "Email";
                case "url":
                case "weburl":
                case "filefullpath":
                case "filefolder":
                case "filename":
                case "filepath":
                    return "Url";
                case "personalfullname":
                case "personalnameprefix":
                case "personalgivenname":
                case "personalmiddlename":
                case "personalsurname":
                case "personalsuffix":
                case "fullname":
                case "name":
                    return "Name";
                case "search":
                    return "Search";
                case "pin":
                    return "Pin";
                case "alpha":
                case "alphacamelcase":
                case "alphalowercase":
                case "alphauppercase":
                case "hanssimplified":
                case "hangulalphabet":
                case "hiraganajapanese":
                case "katakanajapanese":
                    return "Alpha";
                case "maps":
                case "social":
                    return "Social";
                default:
                    return "Normal";
            }
        }

        /// <summary>
        /// Standard iPlus/Avalonia namespace declarations appended to layouts that were stored
        /// without (complete) namespace declarations. Prefixes must match the ones used by the
        /// design generator (see VBDesign/VBDockingManager generated XAML headers).
        /// A null prefix means the default namespace (xmlns="...").
        /// </summary>
        static public readonly (string Prefix, string Namespace)[] C_StandardNamespaceDeclarations = new[]
        {
            ((string)null, "https://github.com/avaloniaui"),
            ("x", "http://schemas.microsoft.com/winfx/2006/xaml"),
            ("s", "http://schemas.abtsoftware.co.uk/scichart"),
            ("vbs", "http://www.iplus-framework.com/shapes/axaml"),
            ("vb", "http://www.iplus-framework.com/axaml"),
            ("vbc", "http://www.iplus-framework.com/scichart/xaml"),
            ("vbm", "http://www.iplus-framework.com/manager/xaml"),
            ("vbv", "http://www.iplus-framework.com/visual/axaml"),
            ("vbr", "http://www.iplus-framework.com/report/axaml"),
        };

        static public string CheckOrUpdateNamespaceInLayout(string xmlLayout)
        {
            if (String.IsNullOrEmpty(xmlLayout))
                return xmlLayout;

            // Force RevertOnFalse="True" on trigger behaviors, also for already-converted
            // layouts that were stored before the property existed. WPF triggers revert
            // their setters when the condition becomes false, so RevertOnFalse is required
            // for WPF-parity on every runtime/designer load.
            xmlLayout = ForceRevertOnFalseOnBehaviors(xmlLayout);
            // Beispiel XAML-Layout
            // <StackPanel>
            //      <Button x:Name="BtnKlick">Klick mich</Button>
            //      <TextBox x:Name="TBAusgabe">HalliHallo</TextBox>
            //  </StackPanel>

            string xmlDeclaration = "";
            string xamlContent = xmlLayout;
            
            // Falls <?xml ....> Deklaration
            int posXmlDekl = xmlLayout.IndexOf("<?xml");
            if (posXmlDekl >= 0)
            {
                // Finde nächste öffnende Klammer
                int posNextTag = xmlLayout.IndexOf("<", posXmlDekl + 1);
                if (posNextTag >= 0)
                {
                    // Preserve the XML declaration
                    xmlDeclaration = xmlLayout.Substring(0, posNextTag);
                    xamlContent = xmlLayout.Substring(posNextTag);
                    // Repair designs whose line break between the XML declaration and the
                    // root element was stored as literal "\n" text (e.g. by a faulty
                    // generator that left the C# escape unprocessed). A backslash at root
                    // level is never valid XML and makes the parser throw "Data at the
                    // root level is invalid". Only this gap is repaired; literal "\n"
                    // inside element content is a legitimate convention and stays untouched.
                    if (xmlDeclaration.Contains("\\"))
                        xmlDeclaration = xmlDeclaration.Replace("\\r\\n", "\r\n").Replace("\\n", "\n").Replace("\\r", "\r");
                }
            }

            int pos1 = xamlContent.IndexOf(">");
            string part1 = "";
            string part2 = "";
            if (pos1 > 0)
            {
                part1 = xamlContent.Substring(0, pos1);
                part2 = xamlContent.Substring(pos1);
            }

            // Self-closing root element ("<Grid/>"): part1 ends with '/'. Remember and
            // re-append it after the namespace declarations, otherwise the result is invalid.
            bool selfClosingRoot = part1.EndsWith("/");
            if (selfClosingRoot)
                part1 = part1.Substring(0, part1.Length - 1);

            // Falls keine Namespace-Deklaration im Root-Element vorhanden, dann füge ein
            if (part1.IndexOf("xmlns") < 0)
            {
                foreach (string nameSpace in ACxmlnsResolver.NamespaceList)
                {
                    part1 += " " + nameSpace;
                }
            }

            // Ensure the standard iPlus namespace prefixes are declared as well. Layouts that
            // were stored WITHOUT any namespace declarations (e.g. hand-written designs like
            // "<vb:VBDockingManager ...>") use prefixes such as 'vb:' which XamlX cannot
            // resolve unless they are explicitly declared. ACxmlnsResolver.NamespaceList only
            // contains the default namespace and 'x', so append the well-known iPlus prefixes
            // here (same set as in generated designs). Missing prefixes are added individually
            // so layouts that already declare some namespaces keep working.
            foreach ((string prefix, string ns) in C_StandardNamespaceDeclarations)
            {
                string declaration = prefix == null ? "xmlns=" : ("xmlns:" + prefix + "=");
                if (!part1.Contains(declaration))
                    part1 += " " + (prefix == null ? "xmlns=\"" + ns + "\"" : "xmlns:" + prefix + "=\"" + ns + "\"");
            }

            if (selfClosingRoot)
                part1 += "/";

            string result = xmlDeclaration + part1 + part2;

            // OxyPlot: The CLR namespace is "OxyPlot.Avalonia" in both variants, but the assembly
            // name differs: fork builds "OxyPlot.Avalonia.dll", NuGet package "OxyPlot.Avalonia12.dll".
            // Stored layouts may hard-code either variant (the loaded XAML is persisted back into
            // XMLDesign2), so rewrite in BOTH directions depending on which assembly is loaded.
            // If neither is loaded yet, default to the NuGet name (previous behavior).
            bool forkLoaded = AppDomain.CurrentDomain.GetAssemblies()
                .Any(a => a.GetName().Name == "OxyPlot.Avalonia");
            if (forkLoaded)
            {
                // Fork build: stored layouts from NuGet deployments use OxyPlot.Avalonia12
                if (result.Contains("assembly=OxyPlot.Avalonia12"))
                {
                    result = System.Text.RegularExpressions.Regex.Replace(result,
                        @"assembly=OxyPlot\.Avalonia12(?![0-9A-Za-z.])", "assembly=OxyPlot.Avalonia");
                }
            }
            else
            {
                // NuGet package (or not loaded yet): stored layouts from fork deployments use OxyPlot.Avalonia
                if (result.Contains("assembly=OxyPlot.Avalonia"))
                {
                    result = System.Text.RegularExpressions.Regex.Replace(result,
                        @"assembly=OxyPlot\.Avalonia(?![0-9A-Za-z.])", "assembly=OxyPlot.Avalonia12");
                }
            }

            return result;
        }

        public static readonly (string WpfPattern, string AvaloniaReplacement, bool IsRegex)[] C_AvaloniaFindAndReplace = new[]
        {
            // Simple string replacements (fast, non-regex)
            ("<Style ", "<ControlTheme ", false),
            ("<Style.Setters>", "<ControlTheme.Setters>", false),
            ("</Style.Setters>", "</ControlTheme.Setters>", false),
            ("</Style>", "</ControlTheme>", false),
            // Convert *.Style property elements to *.Theme (e.g. Border.Style → Border.Theme)
            // The leading dot ensures we don't accidentally match names like GraphEdgeStyle.
            (@"\.(Style)(\s*(?:/>|>))", @".Theme$2", true),
            // Convert Setter Property="Visibility" to Property="IsVisible" with value conversion
            // These remain inside ControlTheme when TargetType differs from the owner element.
            (@"Property=""Visibility""\s+Value=""Collapsed""", @"Property=""IsVisible"" Value=""False""", true),
            (@"Property=""Visibility""\s+Value=""Hidden""", @"Property=""IsVisible"" Value=""False""", true),
            (@"Property=""Visibility""\s+Value=""Visible""", @"Property=""IsVisible"" Value=""True""", true),
            // Fallback: convert Property="Visibility" without value change (may need manual review)
            (@"Property=""Visibility""", @"Property=""IsVisible""", true),
            (" ToolTip=", " ToolTip.Tip=", false),
            // Avalonia uses TreeDataTemplate for hierarchical item templates.
            ("HierarchicalDataTemplate", "TreeDataTemplate", false),
            // Regex with negative lookbehind: "DataGrid.Columns" is a substring of
            // "VBDataGrid.Columns", so a plain replace would corrupt already-prefixed
            // property elements (vb:VBDataGrid.Columns -> vb:VBvb:VBDataGrid.Columns).
            (@"(?<!vb:VB)(?<!VB)DataGrid\.Columns", "vb:VBDataGrid.Columns", true),
            // Resources is inherited by VBDataGrid, but the package DataGrid type can be
            // resolved through a colliding default-namespace type. Qualify the property
            // owner explicitly just like Columns so XamlX uses VBDataGrid in all builds.
            (@"(?<!vb:VB)(?<!VB)DataGrid\.Resources", "vb:VBDataGrid.Resources", true),
            // Avalonia's DataGrid does not have an ItemsPanel property (it does not derive
            // from ItemsControl; row virtualization is built in). Strip the property element
            // including its content, in both unprefixed (WPF) and prefixed forms.
            (@"\s*<(?:vb:)?(?:VB)?DataGrid\.ItemsPanel>.*?</(?:vb:)?(?:VB)?DataGrid\.ItemsPanel>", "", true),
            // RowDetailsTemplate exists on Avalonia DataGrid, but the property element must be
            // prefixed like Columns so it resolves on the VBDataGrid type.
            (@"(?<!vb:VB)(?<!VB)DataGrid\.RowDetailsTemplate", "vb:VBDataGrid.RowDetailsTemplate", true),
            // WPF DataGrid style properties do not exist on Avalonia's DataGrid - it uses
            // ControlTheme-based properties instead:
            //   RowStyle -> RowTheme, CellStyle -> CellTheme,
            //   ColumnHeaderStyle -> ColumnHeaderTheme, RowGroupStyle -> RowGroupTheme.
            // Already-prefixed forms (vb:VBDataGrid.RowStyle) are converted first so the
            // generic rule's negative lookbehind does not skip them.
            (@"VBDataGrid\.RowStyle", "VBDataGrid.RowTheme", true),
            (@"VBDataGrid\.CellStyle", "VBDataGrid.CellTheme", true),
            (@"VBDataGrid\.ColumnHeaderStyle", "VBDataGrid.ColumnHeaderTheme", true),
            (@"VBDataGrid\.RowGroupStyle", "VBDataGrid.RowGroupTheme", true),
            (@"(?<!VB)DataGrid\.RowStyle", "vb:VBDataGrid.RowTheme", true),
            (@"(?<!VB)DataGrid\.CellStyle", "vb:VBDataGrid.CellTheme", true),
            (@"(?<!VB)DataGrid\.ColumnHeaderStyle", "vb:VBDataGrid.ColumnHeaderTheme", true),
            (@"(?<!VB)DataGrid\.RowGroupStyle", "vb:VBDataGrid.RowGroupTheme", true),
            // Setter Property="RowStyle" etc. inside ControlThemes must be converted too.
            (@"Property=""RowStyle""", "Property=\"RowTheme\"", true),
            (@"Property=""CellStyle""", "Property=\"CellTheme\"", true),
            (@"Property=""ColumnHeaderStyle""", "Property=\"ColumnHeaderTheme\"", true),
            (@"Property=""RowGroupStyle""", "Property=\"RowGroupTheme\"", true),
            // GridViewColumn is a custom iPlus type in Avalonia. Property elements must use
            // the VBGridViewColumn owner so XamlX does not resolve GridViewColumn from Avalonia's default namespace.
            ("GridViewColumn.CellTemplate", "vb:VBGridViewColumn.CellTemplate", false),
            ("GridViewColumn.CellTemplateSelector", "vb:VBGridViewColumn.CellTemplateSelector", false),
            // DataGridTemplateColumn must be converted to the iPlus VBDataGridTemplateColumn.
            // The property elements (CellTemplate/CellEditingTemplate) MUST be prefixed with the
            // owner type: the unprefixed <DataGridTemplateColumn.CellTemplate> form resolves
            // DataGridTemplateColumn via the default xmlns, where an internal copy of the type
            // exists in Avalonia.Diagnostics.dll (not accessible) and XamlX fails with
            // "Unable to find suitable setter or adder for property CellTemplate".
            (@"<(?:vb:)?VB?DataGridTemplateColumn(?=[\s>])", "<vb:VBDataGridTemplateColumn", true),
            (@"</(?:vb:)?VB?DataGridTemplateColumn(?=\s*>)", "</vb:VBDataGridTemplateColumn", true),
            (@"(?<!vb:VB)(?<!VB)DataGridTemplateColumn\.CellTemplateSelector", "vb:VBDataGridTemplateColumn.CellTemplateSelector", true),
            (@"(?<!vb:VB)(?<!VB)DataGridTemplateColumn\.CellEditingTemplateSelector", "vb:VBDataGridTemplateColumn.CellEditingTemplateSelector", true),
            (@"(?<!vb:VB)(?<!VB)DataGridTemplateColumn\.CellEditingTemplate", "vb:VBDataGridTemplateColumn.CellEditingTemplate", true),
            (@"(?<!vb:VB)(?<!VB)DataGridTemplateColumn\.CellTemplate", "vb:VBDataGridTemplateColumn.CellTemplate", true),
            (@"<DataGridTextColumn(?=[\s>])", "<vb:VBDataGridTextColumn", true),
            (@"</DataGridTextColumn(?=\s*>)", "</vb:VBDataGridTextColumn", true),
            ("AllowDrop=", "DragDrop.AllowDrop=", false),
            ("<Style", "<ControlTheme", false),
            ("</Style", "</ControlTheme", false),    
            (" Style=", " Theme=", false),    
            (".TreeItemTemplate", ".ItemTemplate", false),
            (" VirtualizingStackPanel.IsVirtualizing=\"True\"", " ", false),
            (" VirtualizingStackPanel.VirtualizationMode=\"Recycling\"", " ", false),
            (" EnableRowVirtualization=\"True\"", "", false),
            (" ScrollViewerVisibility=\"Hidden\"", " ScrollViewerVisibility=\"False\"", false),
            (" Visibility=\"Hidden\"", " IsVisible=\"False\"", false),
            (" Visibility=\"Collapsed\"", " IsVisible=\"False\"", false),
            (" Visibility=\"Visible\"", " IsVisible=\"True\"", false),
            (" Key=\"", " x:Key=\"", false),
            (" SumVisibility=\"Visible\"", " SumVisibility=\"True\"", false),
            (" SumVisibility=\"Hidden\"", " SumVisibility=\"False\"", false),
            (" SumVisibility=\"Collapsed\"", " SumVisibility=\"False\"", false),
            // Prefixed forms (vb:SumVisibility) - keep the prefix, only convert the value
            (" vb:SumVisibility=\"Visible\"", " vb:SumVisibility=\"True\"", false),
            (" vb:SumVisibility=\"Hidden\"", " vb:SumVisibility=\"False\"", false),
            (" vb:SumVisibility=\"Collapsed\"", " vb:SumVisibility=\"False\"", false),
            (" FillRule=\"Nonzero\"", " FillRule=\"NonZero\"", false),
            // Avalonia has no MouseDoubleClick event; the equivalent gesture event is DoubleTapped
            // (InputElement.DoubleTappedEvent, TappedEventArgs). PreviewMouseDoubleClick has no
            // tunnelling counterpart because DoubleTappedEvent is registered as Bubble only.
            (" PreviewMouseDoubleClick=", " DoubleTapped=", false),
            (" MouseDoubleClick=", " DoubleTapped=", false),
            (" MouseDown=", " PointerPressed=", false),
            (" MouseLeftButtonDown=", " PointerPressed=", false),
            (" MouseRightButtonDown=", " PointerPressed=", false),
            (" MouseUp=", " PointerReleased=", false),
            (" MouseLeftButtonUp=", " PointerReleased=", false),
            (" MouseRightButtonUp=", " PointerReleased=", false),
            (" MouseMove=", " PointerMoved=", false),
            (" MouseEnter=", " PointerEntered=", false),
            (" MouseLeave=", " PointerExited=", false),
            (" MouseWheel=", " PointerWheelChanged=", false),
            // Convert WPF IsMouseOver to Avalonia IsPointerOver
            (@"\bIsMouseOver\b", "IsPointerOver", true),
            (@" ?PreviewMouseLeftButtonDown=""\{vb:VBDelegate (.*?)\}""", @" PointerPressed=""{vb:VBDelegate $1, HandlePreviewEvents=True}""", true),
            (@" ?PreviewMouseRightButtonDown=""\{vb:VBDelegate (.*?)\}""", @" PointerPressed=""{vb:VBDelegate $1, HandlePreviewEvents=True}""", true),
            (@" ?PreviewMouseLeftButtonUp=""\{vb:VBDelegate (.*?)\}""", @" PointerReleased=""{vb:VBDelegate $1, HandlePreviewEvents=True}""", true),
            (@" ?PreviewMouseRightButtonUp=""\{vb:VBDelegate (.*?)\}""", @" PointerReleased=""{vb:VBDelegate $1, HandlePreviewEvents=True}""", true),
            (@" ?PreviewKeyDown=""\{vb:VBDelegate (.*?)\}""", @" KeyDown=""{vb:VBDelegate $1, HandlePreviewEvents=True}""", true),
            (@" ?PreviewKeyUp=""\{vb:VBDelegate (.*?)\}""", @" KeyUp=""{vb:VBDelegate $1, HandlePreviewEvents=True}""", true),
            (@" ?PreviewMouseLeftButtonDown=""\{vb:VBDelegateExtension (.*?)\}""", @" PointerPressed=""{vb:VBDelegate $1, HandlePreviewEvents=True}""", true),
            (@" ?PreviewMouseRightButtonDown=""\{vb:VBDelegateExtension (.*?)\}""", @" PointerPressed=""{vb:VBDelegate $1, HandlePreviewEvents=True}""", true),
            (@" ?PreviewMouseLeftButtonUp=""\{vb:VBDelegateExtension (.*?)\}""", @" PointerReleased=""{vb:VBDelegate $1, HandlePreviewEvents=True}""", true),
            (@" ?PreviewMouseRightButtonUp=""\{vb:VBDelegateExtension (.*?)\}""", @" PointerReleased=""{vb:VBDelegate $1, HandlePreviewEvents=True}""", true),
            (@" ?PreviewKeyDown=""\{vb:VBDelegateExtension (.*?)\}""", @" KeyDown=""{vb:VBDelegate $1, HandlePreviewEvents=True}""", true),
            (@" ?PreviewKeyUp=""\{vb:VBDelegateExtension (.*?)\}""", @" KeyUp=""{vb:VBDelegate $1, HandlePreviewEvents=True}""", true),
            // Bare PreviewMouseUp/PreviewMouseDown (without Left/Right) with markup extensions
            (@" ?PreviewMouseUp=""\{vb:VBDelegate (.*?)\}""", @" PointerReleased=""{vb:VBDelegate $1, HandlePreviewEvents=True}""", true),
            (@" ?PreviewMouseDown=""\{vb:VBDelegate (.*?)\}""", @" PointerPressed=""{vb:VBDelegate $1, HandlePreviewEvents=True}""", true),
            (@" ?PreviewMouseUp=""\{vb:VBDelegateExtension (.*?)\}""", @" PointerReleased=""{vb:VBDelegate $1, HandlePreviewEvents=True}""", true),
            (@" ?PreviewMouseDown=""\{vb:VBDelegateExtension (.*?)\}""", @" PointerPressed=""{vb:VBDelegate $1, HandlePreviewEvents=True}""", true),
            
            (" ColorInterpolationMode=\"SRgbLinearInterpolation\"", " ", false),
            (" MappingMode=\"RelativeToBoundingBox\"", " ", false),
            ("Property=\"X2\" Value=\"1\"", "Property=\"EndPoint\" Value=\"1,0\"", false),
            ("Property=\"Y2\" Value=\"1\"", "Property=\"EndPoint\" Value=\"0,1\"", false),
            ("RelativeSource={x:Static RelativeSource.Self}}", "RelativeSource={RelativeSource Self}}", false),
            ("StrokeLineJoin=", "StrokeJoin=", false),
            // Avalonia DataGrid has only RowHeight (no MinRowHeight/MaxRowHeight like WPF).
            // Map MinRowHeight/MaxRowHeight setters to RowHeight.
            (@"Property=""MinRowHeight""", @"Property=""RowHeight""", true),
            (@"Property=""MaxRowHeight""", @"Property=""RowHeight""", true),
            (" RelativeTransform=\"Identity\"", " ", false),
            (" Transform=\"Identity\"", " ", false),
            ("GlassEffect=\"Visible\"", "GlassEffect=\"True\"", false),
            ("GlassEffect=\"Hidden\"", "GlassEffect=\"False\"", false),
            ("GlassEffect=\"Collapsed\"", "GlassEffect=\"False\"", false),
            ("Rotor=\"Visible\"", "Rotor=\"True\"", false),
            ("Rotor=\"Hidden\"", "Rotor=\"False\"", false),
            ("Rotor=\"Collapsed\"", "Rotor=\"False\"", false),
            ("<vb:VBInstanceInfo x:Key=", "<vb:VBInstanceInfo Key=", false),
            ("Visibility=\"{vb:VBBinding Converter={vb:ConverterVisibilitySingle UseCollapsed=True,c ACUrlCommand=\\Environment!GetVisibilityForPANotifyState},", "IsVisible=\"{vb:VBBinding Converter={vb:ConverterObject ACUrlCommand=\\Environment!GetVisibilityForPANotifyStateAv},", false),
            ("ListBox.ItemContainerStyle", "ListBox.ItemContainerTheme", false),
            // Visibility to IsVisible converters
            (@"\bVisibility=""\{vb:VBBinding\s+Converter=\{vb:VisibilityNullConverter\}([^""]*?)\}""", @"IsVisible=""{vb:VBBinding Converter={x:Static vb:IsVisibleNullConverter.Current}$1}""", true),
            (@"\bVisibility=""\{vb:VBBinding\s+([^""]*?),\s*Converter=\{vb:VisibilityNullConverter\}\}""", @"IsVisible=""{vb:VBBinding $1, Converter={x:Static vb:IsVisibleNullConverter.Current}}""", true),
            (@"\bVisibility=""\{vb:VBBinding\s+Converter=\{vb:ConverterVisibilityBool\}([^""]*?)\}""", @"IsVisible=""{vb:VBBinding Converter={x:Static vb:ConverterIsVisibleBool.Current}$1}""", true),
            (@"\bVisibility=""\{vb:VBBinding\s+Converter=\{vb:ConverterVisibilityInverseBool\}([^""]*?)\}""", @"IsVisible=""{vb:VBBinding Converter={x:Static vb:ConverterIsVisibleInverseBool.Current}$1}""", true),
            // vb:VBBinding with arguments BEFORE the converter, e.g.
            // Visibility="{vb:VBBinding VBContent=ShowScaleGross, Converter={vb:ConverterVisibilityInverseBool}}"
            (@"\bVisibility=""\{vb:VBBinding\s+([^""]*?),\s*Converter=\{vb:ConverterVisibilityBool\}\}""", @"IsVisible=""{vb:VBBinding $1, Converter={x:Static vb:ConverterIsVisibleBool.Current}}""", true),
            (@"\bVisibility=""\{vb:VBBinding\s+([^""]*?),\s*Converter=\{vb:ConverterVisibilityInverseBool\}\}""", @"IsVisible=""{vb:VBBinding $1, Converter={x:Static vb:ConverterIsVisibleInverseBool.Current}}""", true),
            (@"\bVisibility=""\{vb:VBBinding\s+Converter=\{vb:ConverterVisibilitySingle([^""]*?)\}([^""]*?)\}""", @"IsVisible=""{vb:VBBinding Converter={vb:ConverterIsVisibleSingle$1}$2}""", true),
            (@"\bVisibility=""\{vb:VBBinding\s+([^""]*?),\s*Converter=\{vb:ConverterControlModesVisibility\}\}""", @"IsVisible=""{vb:VBBinding $1, Converter={x:Static vb:ConverterControlModesVisibility.Current}}""", true),
            (@"\bVisibility=""\{Binding\s+Converter=\{vb:VisibilityNullConverter\}([^""]*?)\}""", @"IsVisible=""{Binding Converter={x:Static vb:IsVisibleNullConverter.Current}$1}""", true),
            (@"\bVisibility=""\{Binding\s+([^""]*?),\s*Converter=\{vb:VisibilityNullConverter\}\}""", @"IsVisible=""{Binding $1, Converter={x:Static vb:IsVisibleNullConverter.Current}}""", true),
            (@"\bVisibility=""\{Binding\s+([^""]*?),\s*Converter=\{vb:ConverterVisibilityBool\}\}""", @"IsVisible=""{Binding $1, Converter={x:Static vb:ConverterIsVisibleBool.Current}}""", true),
            (@"\bVisibility=""\{Binding\s+([^""]*?),\s*Converter=\{vb:ConverterVisibilityInverseBool\}\}""", @"IsVisible=""{Binding $1, Converter={x:Static vb:ConverterIsVisibleInverseBool.Current}}""", true),
            (@"\bVisibility=""\{Binding\s+Converter=\{vb:ConverterVisibilitySingle([^""]*?)\}([^""]*?)\}""", @"IsVisible=""{Binding Converter={vb:ConverterIsVisibleSingle$1}$2}""", true),
            (@"\bVisibility=""\{Binding\s+([^""]*?),\s*Converter=\{vb:ConverterControlModesVisibility\}\}""", @"IsVisible=""{Binding $1, Converter={x:Static vb:ConverterControlModesVisibility.Current}}""", true),
            // WPF ObjectEqualsVisbilityConverter: exists in the Avalonia port with a Current
            // singleton, but Visibility must become IsVisible and the converter must be
            // referenced as {x:Static vb:ObjectEqualsVisbilityConverter.Current}.
            // Typical form: Visibility="{vb:VBBinding Converter={vb:ObjectEqualsVisbilityConverter}, VBContent=X, ConverterParameter={x:Static local:SomeEnum.Value}}"
            (@"\bVisibility=""\{vb:VBBinding\s+Converter=\{vb:ObjectEqualsVisbilityConverter\}([^""]*?)\}""", @"IsVisible=""{vb:VBBinding Converter={x:Static vb:ObjectEqualsVisbilityConverter.Current}$1}""", true),
            (@"\bVisibility=""\{vb:VBBinding\s+([^""]*?),\s*Converter=\{vb:ObjectEqualsVisbilityConverter\}\}""", @"IsVisible=""{vb:VBBinding $1, Converter={x:Static vb:ObjectEqualsVisbilityConverter.Current}}""", true),
            // Visibility to IsVisible converters – {x:Static ...Current} form (Binding with path + x:Static converter)
            (@"\bVisibility=""\{(vb:VBBinding|Binding)\s+([^""]*?),\s*Converter=\{x:Static\s+vb:VisibilityNullConverter\.Current\}\}""", @"IsVisible=""{$1 $2, Converter={x:Static vb:IsVisibleNullConverter.Current}}""", true),
            (@"\bVisibility=""\{(vb:VBBinding|Binding)\s+Converter=\{x:Static\s+vb:VisibilityNullConverter\.Current\}([^""]*?)\}""", @"IsVisible=""{$1 Converter={x:Static vb:IsVisibleNullConverter.Current}$2}""", true),
            (@"\bVisibility=""\{(vb:VBBinding|Binding)\s+([^""]*?),\s*Converter=\{x:Static\s+vb:ConverterVisibilityBool\.Current\}\}""", @"IsVisible=""{$1 $2, Converter={x:Static vb:ConverterIsVisibleBool.Current}}""", true),
            (@"\bVisibility=""\{(vb:VBBinding|Binding)\s+Converter=\{x:Static\s+vb:ConverterVisibilityBool\.Current\}([^""]*?)\}""", @"IsVisible=""{$1 Converter={x:Static vb:ConverterIsVisibleBool.Current}$2}""", true),
            (@"\bVisibility=""\{(vb:VBBinding|Binding)\s+([^""]*?),\s*Converter=\{x:Static\s+vb:ConverterVisibilityInverseBool\.Current\}\}""", @"IsVisible=""{$1 $2, Converter={x:Static vb:ConverterIsVisibleInverseBool.Current}}""", true),
            (@"\bVisibility=""\{(vb:VBBinding|Binding)\s+Converter=\{x:Static\s+vb:ConverterVisibilityInverseBool\.Current\}([^""]*?)\}""", @"IsVisible=""{$1 Converter={x:Static vb:ConverterIsVisibleInverseBool.Current}$2}""", true),
            (@"\bVisibility=""\{(vb:VBBinding|Binding)\s+([^""]*?),\s*Converter=\{x:Static\s+vb:ConverterControlModesVisibility\.Current\}\}""", @"IsVisible=""{$1 $2, Converter={x:Static vb:ConverterControlModesVisibility.Current}}""", true),
            (@"\bVisibility=""\{(vb:VBBinding|Binding)\s+Converter=\{x:Static\s+vb:ConverterControlModesVisibility\.Current\}([^""]*?)\}""", @"IsVisible=""{$1 Converter={x:Static vb:ConverterControlModesVisibility.Current}$2}""", true),

            // Regex-based patterns for complex multi-line replacements
            (@"<vb:VBTreeView\.TreeItemTemplate>\s*<DataTemplate>", "<TreeView.ItemTemplate>\n    <TreeDataTemplate ItemsSource=\"{Binding VisibleItemsT}\">", true),
            (@"<vb:VBTreeView\.ItemTemplate>\s*<DataTemplate>", "<TreeView.ItemTemplate>\n    <TreeDataTemplate ItemsSource=\"{Binding VisibleItemsT}\">", true),
            (@"<TreeView\.TreeItemTemplate>\s*<DataTemplate>", "<TreeView.ItemTemplate>\n    <TreeDataTemplate ItemsSource=\"{Binding VisibleItemsT}\">", true),
            (@"<TreeView\.ItemTemplate>\s*<DataTemplate>", "<TreeView.ItemTemplate>\n    <TreeDataTemplate ItemsSource=\"{Binding VisibleItemsT}\">", true),
            (@"</DataTemplate>\s*</vb:VBTreeView\.TreeItemTemplate>", "</TreeDataTemplate>\n</TreeView.ItemTemplate>", true),
            (@"</DataTemplate>\s*</vb:VBTreeView\.ItemTemplate>", "</TreeDataTemplate>\n</TreeView.ItemTemplate>", true),
            (@"</DataTemplate>\s*</TreeView\.TreeItemTemplate>", "</TreeDataTemplate>\n</TreeView.ItemTemplate>", true),
            (@"</DataTemplate>\s*</TreeView\.ItemTemplate>", "</TreeDataTemplate>\n</TreeView.ItemTemplate>", true),
            (@"\bACStateBrush\b", "ACStateBrushAv", true),
            (@"\bBrushButtonText\b", "BrushButtonTextAv", true),
            (@"\bBrushOnOff\b", "BrushOnOffAv", true),
            (@"\bBrushTextRed\b", "BrushTextRedAv", true),
            (@"\bDropShadowEffect\b", "DropShadowDirectionEffect", true),
            (@"\bUIElement\b", "Control", true),
            (@"\bFrameworkElement\b", "Control", true),

            // Remove CenterX and CenterY from SkewTransform
            (@"<SkewTransform\s+([^>]*?)CenterX=""[^""]*""\s*", @"<SkewTransform $1", true),
            (@"<SkewTransform\s+([^>]*?)CenterY=""[^""]*""\s*", @"<SkewTransform $1", true),

            // Remove obsolete Shape property not available in Avalonia.
            (@"\s+StrokeMiterLimit=""[^""]*""", "", true),

            // Remove obsolete Shape property not available in Avalonia (no Pen.DashCap exists).
            (@"\s+StrokeDashCap=""[^""]*""", "", true),

            // Pen property mapping: StartLineCap -> LineCap, removal of EndLineCap
            (@"<Pen\s+([^>]*?)StartLineCap=""([^""]*)""([^>]*?)", @"<Pen $1LineCap=""$2""$3", true),
            (@"<Pen\s+([^>]*?)\s+EndLineCap=""[^""]*""([^>]*?)", @"<Pen $1$2", true),
            (@"<Pen\s+([^>]*?)\s+DashCap=""[^""]*""([^>]*?)", @"<Pen $1$2", true),

            // ImageBrush property mapping: Viewport -> SourceRect, ImageSource -> Source, removal of ViewportUnits
            (@"<ImageBrush\s+([^>]*?)Viewport=""([^""]*)""([^>]*?)", @"<ImageBrush $1SourceRect=""$2""$3", true),
            (@"<ImageBrush\s+([^>]*?)ImageSource=""([^""]*)""([^>]*?)", @"<ImageBrush $1Source=""$2""$3", true),
            (@"<ImageBrush\s+([^>]*?)\s+ViewportUnits=""[^""]*""([^>]*?)", @"<ImageBrush $1$2", true),
            (@"<DrawingBrush\s+([^>]*?)Viewbox=""([^""]*)""([^>]*?)", @"<DrawingBrush $1SourceRect=""$2""$3", true),
            (@"<DrawingBrush\s+([^>]*?)\s+ViewboxUnits=""[^""]*""([^>]*?)", @"<DrawingBrush $1$2", true),
            (@"<DrawingBrush\s+([^>]*?)x:Key=""[^""]*""([^>]*?)", @"<DrawingBrush $1$2", true),
            (@"<DrawingBrush\s+([^>]*?)\s+Key=""[^""]*""([^>]*?)", @"<DrawingBrush $1$2", true),

            // Convert Image with VBStaticResource to VBDynamicImage (with ResourceKey parameter)
            (@"<Image\s+([^>]*?)Source=""\{vb:VBStaticResource\s+ResourceKey=([^,}]+)[^}]*\}""([^>]*?)(/?>)", @"<vb:VBDynamicImage $1VBContent=""$2""$3$4", true),
            // Convert Image with VBStaticResource to VBDynamicImage (with positional ResourceKey)
            (@"<Image\s+([^>]*?)Source=""\{vb:VBStaticResource\s+([^,}]+)\}""([^>]*?)(/?>)", @"<vb:VBDynamicImage $1VBContent=""$2""$3$4", true),
            // Convert Image with VBStaticResource to VBDynamicImage (no ResourceKey - keep VBContent if already present)
            (@"<Image\s+([^>]*?)Source=""\{vb:VBStaticResource\s*\}""([^>]*?)(/?>)", @"<vb:VBDynamicImage $1$2$3", true),

            // Convert WPF raw matrix string (6 comma-separated numbers) to Avalonia matrix() syntax.
            // WPF: RenderTransform="M11,M12,M21,M22,OffX,OffY"
            // Avalonia: RenderTransform="matrix(M11,M12,M21,M22,OffX,OffY)"
            // Note: no spaces between values — Avalonia's ParseCommaDelimitedValues does not trim the last value.
            (@"RenderTransform=""(-?[\d.]+(?:[eE][+-]?\d+)?),\s*(-?[\d.]+(?:[eE][+-]?\d+)?),\s*(-?[\d.]+(?:[eE][+-]?\d+)?),\s*(-?[\d.]+(?:[eE][+-]?\d+)?),\s*(-?[\d.]+(?:[eE][+-]?\d+)?),\s*(-?[\d.]+(?:[eE][+-]?\d+)?)""", @"RenderTransform=""matrix($1,$2,$3,$4,$5,$6)""", true),

            // Convert StrokeDashArray spaces into commas for Avalonia
            // This pattern specifically targets space-separated numbers inside StrokeDashArray quotes.
            // Simplified regex to match single pairs and relies on multiple passes if needed, 
            // but global replacement in Regex.Replace (which is used here) handles it if the pattern is right.
            (@"\bStrokeDashArray=""([\d\s.]+)""", @"StrokeDashArray=""$1""", true), // Helper to find them, but we need a more surgical replacement for the spaces themselves.
            // Note: The conversion engine usually runs these patterns. If we want to replace spaces with commas INSIDE the value:
            // We use a lookahead/lookbehind approach or a specialized mapping.
            (@"\bStrokeDashArray=""([^""]*?\d)\s+(\d[^""]*?)\""", @"StrokeDashArray=""$1,$2""", true),

            // Convert WPF pack://application URIs to Avalonia avares:// URIs
            // e.g. pack://application:,,,/MyAssembly;component/Images/icon.png → avares://MyAssembly/Images/icon.png
            (@"pack://application:[,\s]*/([^\s;""']+?);component/([^\s>""']+)", @"avares://$1/$2", true),

            // Convert clr-namespace references to the gip.core.layoutengine assembly (including
            // sub-namespaces like gip.core.layoutengine.gantt) to the Avalonia .avui variants.
            // e.g. clr-namespace:gip.core.layoutengine.gantt;assembly=gip.core.layoutengine
            //   -> clr-namespace:gip.core.layoutengine.avui.gantt;assembly=gip.core.layoutengine.avui
            // Already-converted namespaces (containing .avui) don't match because the assembly
            // part must be exactly 'gip.core.layoutengine' without the .avui suffix.
            // Capture only the sub-namespace suffix (e.g. ".gantt"), so it can be appended
            // after the ".avui" prefix without duplicating the base namespace.
            (@"clr-namespace:gip\.core\.layoutengine((?:\.[\w]+)*);assembly=gip\.core\.layoutengine(?=[\s"">])", @"clr-namespace:gip.core.layoutengine.avui$1;assembly=gip.core.layoutengine.avui", true),

            // Note: xmlns removal from child elements is handled separately in XAMLDesign property to preserve root element xmlns
        };

        /// <summary>
        /// Checks whether the owner element's tag name matches the TargetType of a Style/ControlTheme.
        /// Returns true if they match or if TargetType is empty (meaning the style applies to the owner).
        /// Direct Owner.Style/Owner.Theme properties are handled separately because their assignment
        /// target remains the owner when TargetType names a compatible base type.
        /// </summary>
        private static bool OwnerMatchesTargetType(XmlElement ownerElement, string targetType)
        {
            if (string.IsNullOrWhiteSpace(targetType))
                return true;

            // Extract the type name from TargetType, e.g.:
            //   "{x:Type vb:VBGraphEdge}" -> "VBGraphEdge"
            //   "{x:Type Border}" -> "Border"
            //   "Border" -> "Border"
            string targetTypeName = targetType;
            if (targetType.IndexOf('{') >= 0 && targetType.IndexOf('}') >= 0)
            {
                var inner = targetType.Substring(targetType.IndexOf('{') + 1, targetType.LastIndexOf('}') - targetType.IndexOf('{') - 1);
                inner = inner.Trim();
                // Strip {x:Type ...} prefix
                const string typePrefix = "x:Type ";
                if (inner.StartsWith(typePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    inner = inner.Substring(typePrefix.Length).Trim();
                }
                // Strip namespace prefix (e.g. "vb:" or "ctrl:")
                int colonIndex = inner.IndexOf(':');
                if (colonIndex >= 0)
                {
                    inner = inner.Substring(colonIndex + 1);
                }
                targetTypeName = inner;
            }
            else if (targetType.IndexOf(':') > 0)
            {
                // Handle "ns:TypeName" without braces
                int colonIndex = targetType.LastIndexOf(':');
                targetTypeName = targetType.Substring(colonIndex + 1);
            }

            // Extract owner element's local name (without namespace prefix)
            string ownerLocalName = ownerElement.LocalName;

            return string.Equals(ownerLocalName, targetTypeName, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsDirectOwnerStyleProperty(XmlElement ownerElement, XmlElement styleProperty)
        {
            string propertyName = styleProperty.LocalName;
            string ownerName = ownerElement.LocalName;

            return string.Equals(propertyName, ownerName + ".Style", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(propertyName, ownerName + ".Theme", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsRedundantOwnerControlTheme(XmlElement controlTheme)
        {
            if (controlTheme.ChildNodes.OfType<XmlElement>().Any())
                return false;

            foreach (var attribute in controlTheme.Attributes.OfType<XmlAttribute>())
            {
                if (!string.Equals(attribute.LocalName, "TargetType", StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Strips a leading XML declaration (&lt;?xml ...&gt;) from the input and returns it in <paramref name="declaration"/>.
        /// Returns the rest of the string (trimmed of leading whitespace).
        /// </summary>
        private static string StripXmlDeclaration(string xaml, out string declaration)
        {
            declaration = null;
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            var trimmed = xaml.TrimStart();
            if (trimmed.StartsWith("<?xml", StringComparison.Ordinal))
            {
                var closeIndex = trimmed.IndexOf("?>", StringComparison.Ordinal);
                if (closeIndex > 0)
                {
                    declaration = trimmed.Substring(0, closeIndex + 2).Trim();
                    return trimmed.Substring(closeIndex + 2).TrimStart();
                }
            }

            return xaml;
        }

        /// <summary>
        /// Wraps content of Setter.Value in ToolTip.Tip setters into a Template element
        /// and removes WPF-only PlacementTarget DataContext bindings from tooltips.
        /// </summary>
        private static string WrapToolTipTipInTemplate(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            try
            {
                var body = StripXmlDeclaration(xaml, out string xmlDecl);
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml("<Root>" + body + "</Root>");

                var setters = doc.SelectNodes("//*[local-name()='Setter']")
                    ?.OfType<XmlElement>()
                    .ToList();

                if (setters == null || setters.Count == 0)
                    return xaml;

                foreach (var setter in setters)
                {
                    var prop = setter.GetAttribute("Property");
                    if (!string.Equals(prop, "ToolTip.Tip", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(prop, "ToolTip", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var valueElement = setter.ChildNodes
                        .OfType<XmlElement>()
                        .FirstOrDefault(e => string.Equals(e.LocalName, "Setter.Value", StringComparison.OrdinalIgnoreCase));

                    if (valueElement == null)
                        continue;

                    RemoveWpfToolTipPlacementTargetDataContext(valueElement);

                    var childElements = valueElement.ChildNodes.OfType<XmlElement>().ToList();
                    if (childElements.Count == 0)
                        continue;

                    // Already wrapped in a single Template element.
                    if (childElements.Count == 1
                        && string.Equals(childElements[0].LocalName, "Template", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var nodesToWrap = valueElement.ChildNodes.Cast<XmlNode>().ToList();

                    XmlElement template = string.IsNullOrEmpty(valueElement.NamespaceURI)
                        ? doc.CreateElement("Template")
                        : doc.CreateElement("Template", valueElement.NamespaceURI);

                    valueElement.RemoveAll();
                    valueElement.AppendChild(template);

                    foreach (var node in nodesToWrap)
                    {
                        template.AppendChild(node);
                    }
                }

                var result = doc.DocumentElement?.InnerXml ?? body;
                if (!string.IsNullOrEmpty(xmlDecl))
                    result = xmlDecl + Environment.NewLine + result;

                return result;
            }
            catch
            {
                return xaml;
            }
        }

        private static void RemoveWpfToolTipPlacementTargetDataContext(XmlElement valueElement)
        {
            var toolTips = valueElement.SelectNodes(".//*[local-name()='ToolTip']")
                ?.OfType<XmlElement>()
                .ToList();
            if (toolTips == null)
                return;

            foreach (var toolTip in toolTips)
            {
                string dataContext = toolTip.GetAttribute("DataContext");
                if (string.IsNullOrWhiteSpace(dataContext)
                    || dataContext.IndexOf("PlacementTarget", StringComparison.OrdinalIgnoreCase) < 0
                    || dataContext.IndexOf("RelativeSource", StringComparison.OrdinalIgnoreCase) < 0
                    || dataContext.IndexOf("Self", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                // WPF ToolTip exposes PlacementTarget on the tooltip itself. Avalonia resolves
                // the popup's DataContext from its adorned control, so this binding must be
                // removed to retain the inherited VBVisual/component DataContext.
                toolTip.RemoveAttribute("DataContext");
                RemoveToolTipContentACComponentPrefix(toolTip);
            }
        }

        private static void RemoveToolTipContentACComponentPrefix(XmlElement toolTip)
        {
            foreach (var element in toolTip.SelectNodes(".//*")
                .OfType<XmlElement>()
                .Prepend(toolTip))
            {
                foreach (var attribute in element.Attributes.OfType<XmlAttribute>().ToList())
                {
                    if (string.Equals(element.LocalName, "Binding", StringComparison.OrdinalIgnoreCase)
                        && string.Equals(attribute.LocalName, "Path", StringComparison.OrdinalIgnoreCase))
                    {
                        if (attribute.Value.StartsWith("ContentACComponent.", StringComparison.Ordinal))
                            attribute.Value = attribute.Value.Substring("ContentACComponent.".Length);
                    }
                    else if (attribute.Value.IndexOf("Binding", StringComparison.OrdinalIgnoreCase) >= 0
                        && attribute.Value.IndexOf("ContentACComponent.", StringComparison.Ordinal) >= 0)
                    {
                        attribute.Value = Regex.Replace(
                            attribute.Value,
                            @"(\{\s*Binding\b[^}]*?\bPath\s*=\s*)ContentACComponent\.",
                            "$1",
                            RegexOptions.IgnoreCase);
                        attribute.Value = Regex.Replace(
                            attribute.Value,
                            @"(\{\s*Binding\s+)ContentACComponent\.",
                            "$1",
                            RegexOptions.IgnoreCase);
                    }
                }
            }
        }

        private static string MoveDataTemplateResourcesToOwner(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            try
            {
                var doc = new XmlDocument
                {
                    PreserveWhitespace = true
                };
                doc.LoadXml(xaml);

                var templates = doc.SelectNodes("//*[local-name()='DataTemplate']")?
                    .OfType<XmlNode>()
                    .OfType<XmlElement>()
                    .ToList();
                if (templates == null || templates.Count == 0)
                    return xaml;

                foreach (var template in templates)
                {
                    var resourcesProperty = template.ChildNodes
                        .OfType<XmlElement>()
                        .FirstOrDefault(element => string.Equals(element.LocalName, "DataTemplate.Resources", StringComparison.OrdinalIgnoreCase));
                    if (resourcesProperty == null)
                        continue;

                    var sourceDictionary = resourcesProperty.ChildNodes
                        .OfType<XmlElement>()
                        .FirstOrDefault(element => string.Equals(element.LocalName, "ResourceDictionary", StringComparison.OrdinalIgnoreCase));
                    if (sourceDictionary == null)
                        continue;

                    var owner = FindDataTemplateResourceOwner(template);
                    if (owner == null)
                        continue;

                    var targetResources = owner.ChildNodes
                        .OfType<XmlElement>()
                        .FirstOrDefault(element => string.Equals(element.LocalName, owner.LocalName + ".Resources", StringComparison.OrdinalIgnoreCase) ||
                                                   string.Equals(element.LocalName, "Resources", StringComparison.OrdinalIgnoreCase));
                    if (targetResources == null)
                    {
                        targetResources = doc.CreateElement(owner.Prefix, owner.LocalName + ".Resources", owner.NamespaceURI);
                        owner.AppendChild(targetResources);
                    }

                    var targetDictionary = targetResources.ChildNodes
                        .OfType<XmlElement>()
                        .FirstOrDefault(element => string.Equals(element.LocalName, "ResourceDictionary", StringComparison.OrdinalIgnoreCase));
                    if (targetDictionary == null)
                    {
                        targetDictionary = doc.CreateElement(sourceDictionary.Prefix, sourceDictionary.LocalName, sourceDictionary.NamespaceURI);
                        targetResources.AppendChild(targetDictionary);
                    }

                    foreach (XmlNode resourceNode in sourceDictionary.ChildNodes.Cast<XmlNode>().ToList())
                        targetDictionary.AppendChild(resourceNode);

                    resourcesProperty.ParentNode?.RemoveChild(resourcesProperty);
                }

                return doc.OuterXml;
            }
            catch
            {
                return xaml;
            }
        }

        private static XmlElement FindDataTemplateResourceOwner(XmlElement template)
        {
            XmlNode current = template.ParentNode;
            while (current is XmlElement element)
            {
                if (string.Equals(element.LocalName, "ResourceDictionary", StringComparison.OrdinalIgnoreCase))
                {
                    current = element.ParentNode;
                    continue;
                }

                if (!element.LocalName.Contains(".", StringComparison.Ordinal))
                    return element;

                current = element.ParentNode;
            }

            return null;
        }

        /// <summary>
        /// Formats XAML with proper indentation and line breaks for readability.
        /// </summary>
        private static string FormatXaml(string xaml)
        {
            if (string.IsNullOrWhiteSpace(xaml))
                return xaml;

            try
            {
                var body = StripXmlDeclaration(xaml, out string xmlDecl);
                var doc = new XmlDocument();
                doc.PreserveWhitespace = false;
                doc.LoadXml("<Root>" + body + "</Root>");

                using (var sw = new StringWriter())
                {
                    var settings = new XmlWriterSettings
                    {
                        Indent = true,
                        IndentChars = "  ",
                        NewLineHandling = NewLineHandling.Entitize,
                        OmitXmlDeclaration = true,
                        Encoding = Encoding.UTF8
                    };

                    using (var writer = XmlWriter.Create(sw, settings))
                    {
                        doc.DocumentElement.WriteContentTo(writer);
                    }

                    var result = sw.ToString();

                    // Restore the XML declaration at the top.
                    if (!string.IsNullOrEmpty(xmlDecl))
                        result = xmlDecl + Environment.NewLine + result;

                    return result;
                }
            }
            catch
            {
                return xaml;
            }
        }

        public static readonly (string WpfPattern, string AvaloniaReplacement, bool IsRegex)[] C_AvaloniaPostFindAndReplace = new[]
        {
            (" ToolTip=", " ToolTip.Tip=", false),
            ("Property=\"ToolTip\"", "Property=\"ToolTip.Tip\"", false),
            // The generic rule (" Key=\"", " x:Key=\"") also rewrites the OxyPlot
            // Axis.Key / Series.Key attribute, which must stay a plain CLR property
            // (PlotModel.GetAxis(key)). Restore it on OxyPlot elements only.
            (@"(<oxy:(?:DateTimeAxis|TimeSpanAxis|LogarithmicAxis|LinearAxis|LineSeries)\b[^>]*?)\sx:Key=""([^""]*)""", @"$1 Key=""$2""", true)
        };
    }
}
