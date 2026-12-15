using System.Collections.Generic;
using UnityEngine;

namespace P4Lite.Editor
{
    /// <summary>Sizes for the Preferences page. Pure, so it's unit-tested.</summary>
    internal static class PreferencesLayout
    {
        /// <summary>Narrowest label column.</summary>
        internal const float k_MinLabelWidth = 180;

        /// <summary>Widest label column. Longer labels are cut off, and their tooltip has the full text.</summary>
        internal const float k_MaxLabelWidth = 320;

        /// <summary>Width of one <see cref="UnityEditor.EditorGUI.indentLevel"/>.</summary>
        internal const float k_IndentWidth = 15;

        /// <summary>Gap between a label and its field.</summary>
        internal const float k_LabelGap = 8;

        /// <summary>Room a narrow page keeps for fields; the label column gives way first.</summary>
        internal const float k_MinFieldWidth = 160;

        /// <summary>Space left of the page, so it lines up with the page title.</summary>
        internal const float k_PageMargin = 6;

        /// <summary>
        /// The label column width: the widest label (text width plus indent) and the gap, kept between
        /// <see cref="k_MinLabelWidth"/> and <see cref="k_MaxLabelWidth"/>.
        /// </summary>
        internal static float LabelWidth(IEnumerable<float> labelWidths)
        {
            float widest = 0;
            foreach (var w in labelWidths)
            {
                widest = Mathf.Max(widest, w);
            }
            return Mathf.Clamp(Mathf.Ceil(widest + k_LabelGap), k_MinLabelWidth, k_MaxLabelWidth);
        }

        /// <summary>
        /// The label column for a page <paramref name="pageWidth"/> wide: <paramref name="preferred"/> if that leaves
        /// <see cref="k_MinFieldWidth"/> for fields, otherwise narrower, but never below <see cref="k_MinLabelWidth"/>.
        /// </summary>
        internal static float FitLabelWidth(float preferred, float pageWidth)
        {
            return Mathf.Max(k_MinLabelWidth, Mathf.Min(preferred, Mathf.Floor(pageWidth - k_MinFieldWidth)));
        }

        /// <summary>Text width plus indent for one label.</summary>
        internal static float WithIndent(float textWidth, int indentLevel)
        {
            return textWidth + indentLevel * k_IndentWidth;
        }
    }
}
