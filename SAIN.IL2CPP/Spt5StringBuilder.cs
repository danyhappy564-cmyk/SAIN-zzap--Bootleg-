using System.Text;
using UnityEngine;

namespace SAIN
{
    /// <summary>
    /// The game's StringBuilder color helpers (EFT.StringExtensions in 4.1) take Il2CppSystem.Text.StringBuilder in the 1.3.5 interop,
    /// so SAIN's debug text (System.Text.StringBuilder) can't use them. Same output as the 4.1 originals; the color name still comes
    /// from the game (DigitsToColorExtension.GetRichTextColor).
    /// </summary>
    public static class Spt5StringBuilderExtensions
    {
        public static void Append(this StringBuilder builder, string text, Color color)
        {
            builder.AppendFormat("<color={0}>{1}</color>", color.GetRichTextColor(), text);
        }

        public static void AppendLine(this StringBuilder builder, string text, Color color)
        {
            builder.AppendFormat("<color={0}>{1}</color>\n", color.GetRichTextColor(), text);
        }

        public static void AppendLabeledValue(this StringBuilder builder, string label, string data, Color labelColor, Color dataColor, bool labelEnabled = true)
        {
            builder.AppendLabeledValue(label, data, labelColor.GetRichTextColor(), dataColor.GetRichTextColor(), labelEnabled);
        }

        public static void AppendLabeledValue(this StringBuilder builder, string label, string data, string labelColor, Color dataColor, bool labelEnabled = true)
        {
            builder.AppendLabeledValue(label, data, labelColor, dataColor.GetRichTextColor(), labelEnabled);
        }

        public static void AppendLabeledValue(this StringBuilder builder, string label, string data, Color labelColor, string dataColor, bool labelEnabled = true)
        {
            builder.AppendLabeledValue(label, data, labelColor.GetRichTextColor(), dataColor, labelEnabled);
        }

        public static void AppendLabeledValue(this StringBuilder builder, string label, string data, string labelColor, string dataColor, bool labelEnabled = true)
        {
            if (labelEnabled)
            {
                builder.AppendFormat("<color={0}>{1}:</color>", labelColor, label);
            }
            builder.AppendFormat("<color={0}>{1}</color>\n", dataColor, data);
        }
    }
}
