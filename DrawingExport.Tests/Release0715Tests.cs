using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using RevitDrawingExport.Core;

namespace DrawingExport.Tests
{
    /// <summary>0.7.15：footprintCategories 未知類別名檢查（命令列把 "Specialty Equipment" 拆壞時要報錯，而不是靜默沒有類別符合）。</summary>
    [TestFixture]
    public class Release0715Tests
    {
        private static readonly string[] Known = { "OST_Furniture", "OST_SpecialityEquipment", "OST_Casework", "OST_Columns", "OST_StructuralColumns" };

        [Test]
        public void Unknown_ValidNamesPass_BothSpellings()
        {
            var set = new HashSet<string> { "Furniture", "Specialty Equipment", "OST_SpecialityEquipment", "OST_CASEWORK", "Structural Columns" };
            Assert.AreEqual(0, FootprintCategoryMath.Unknown(set, Known).Count);
        }

        [Test]
        public void Unknown_ShellMangledNamesAreReported()
        {
            // 0.7.14 實機：pwsh -File ... -FootprintCategories Furniture,"Specialty Equipment" 被拆成 'Furniture,Specialty' 與 'Equipment"'
            var set = new HashSet<string> { "Furniture,Specialty", "Equipment\"" };
            var bad = FootprintCategoryMath.Unknown(set, Known);
            Assert.AreEqual(2, bad.Count);
            CollectionAssert.Contains(bad, "Equipment\"");
        }

        [Test]
        public void Unknown_NoPartialMatch_AndNullMeansNothingToCheck()
        {
            Assert.AreEqual(1, FootprintCategoryMath.Unknown(new HashSet<string> { "Equipment" }, Known).Count, "不做部分比對");
            Assert.AreEqual(0, FootprintCategoryMath.Unknown(null, Known).Count, "null＝全部類別，沒有名稱要查");
            Assert.AreEqual(1, FootprintCategoryMath.Unknown(new HashSet<string> { "Furniture", "Fornichure" }, Known).Count);
        }
    }
}
