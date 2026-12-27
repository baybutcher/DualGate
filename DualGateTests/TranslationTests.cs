using System.Globalization;
using System.Resources;
using DS4Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DualGateTests
{
    [TestClass]
    public class TranslationTests
    {
        // Файл с неверным кодом языка молча остаётся без своей сборки, и сообщения ядра выходят по-английски.
        [TestMethod]
        [DataRow("id", "Aksi")]
        [DataRow("sv", "Verka")]
        public void CoreTranslationIsFoundByLanguageCode(string language, string expected)
        {
            var strings = new ResourceManager("DS4WinWPF.Translations.Strings", typeof(Global).Assembly);
            Assert.AreEqual(expected, strings.GetString("Action", CultureInfo.GetCultureInfo(language)));
        }
    }
}
