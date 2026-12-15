using System.Windows;
using System.Windows.Media;

namespace DayJournal.Design
{
    public static class JournalFonts
    {
        // Both SimSun and SimHei contain CJK and ASCII. A fallback list by itself
        // would let the first face take the entire line, including mixed dates.
        private const string Latin = "0000-024F,1E00-1EFF,FF10-FF19,FF21-FF3A,FF41-FF5A";
        private static FontFamily Mixed(string chinese)
        {
            var family = new FontFamily();
            family.FamilyMaps.Add(new FontFamilyMap
            {
                Unicode = Latin,
                Target = "SimHei, Arial, Global User Interface"
            });
            family.FamilyMaps.Add(new FontFamilyMap
            {
                Target = chinese + ", SimSun-ExtB, SimSun-ExtG, Microsoft YaHei UI, Global User Interface"
            });
            return family;
        }

        internal static readonly (string Label, FontFamily Family)[] Body =
        {
            ("宋体", Mixed("SimSun")),
            ("雅黑", Mixed("Microsoft YaHei UI")),
            ("楷体", Mixed("KaiTi"))
        };

        public static FontFamily Standard => Body[0].Family;
        internal static readonly Typeface Regular = new Typeface(Standard,FontStyles.Normal,
            FontWeights.Normal,FontStretches.Normal);
    }
}
