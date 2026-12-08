namespace Deltinteger.Tests;

/// <summary>The OSTW library ships in Modules/OSTW library and is imported with a path starting with "!".</summary>
[TestClass]
public class BundledLibraryTest
{
    const string ImportLibrary = """import "!OSTW library/library.ostw";""";

    [TestMethod("Bundled OSTW library compiles")]
    public void LibraryCompiles()
    {
        // Importing type-checks every macro and method, even the ones nothing calls.
        Compile(ImportLibrary).AssertOk();
    }

    [TestMethod("Bundled OSTW library macros")]
    public void LibraryMacros()
    {
        Compile(ImportLibrary + """

        rule: "Library macros" {
            define wrappedIndex = PositiveModulo(-1, 5);
            define heightGain = HeightDifferenceBetween(Vector(0, 2, 0), Vector(0, 7, 0));
            define canPay = CanAfford(500, 500);
            define cannotPay = CanAfford(499, 500);
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("wrappedIndex", 4)
        .AssertVariable("heightGain", 5)
        .AssertVariable("canPay", true)
        .AssertVariable("cannotPay", false);
    }
}
