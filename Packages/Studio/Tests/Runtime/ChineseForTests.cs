using NUnit.Framework;
using Studio;

// These tests read the Chinese text, whatever the person at this computer chose.
[SetUpFixture]
public class ChineseForTests
{
    Language before;

    [OneTimeSetUp]
    public void Begin()
    {
        before = Words.Language;
        Words.Language = Language.Chinese;
    }

    [OneTimeTearDown]
    public void End() => Words.Language = before;
}
