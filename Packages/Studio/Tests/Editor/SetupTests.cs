using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Studio.Validation;
using UnityEngine;
using UnityEngine.TestTools;

namespace Studio.Tests
{
    public class SetupTests
    {
        string dir, root, zip;

        [SetUp]
        public void Make()
        {
            dir = Path.Combine(Path.GetTempPath(), "StudioSetup-" + Guid.NewGuid().ToString("N"));
            root = Path.Combine(dir, "UserSettings");
            zip = Path.Combine(dir, "Programs.zip");
            Directory.CreateDirectory(Path.Combine(root, "StudioFace"));
            File.WriteAllText(Path.Combine(root, "StudioFace/daily.json"), "mine");
        }

        [TearDown]
        public void Clear() => Directory.Delete(dir, true);

        static readonly string[] Needed =
        {
            "StudioFace/bin/StudioFace.exe", "StudioFace/bin/libmediapipe.dll", "StudioFace/bin/face_landmarker.task",
            "StudioFace/bin/pose_landmarker_lite.task", "StudioFace/bin/hand_landmarker.task", "StudioOutput/KonekebaOutput.exe",
            "StudioOutput/UnityPlayer.dll", "StudioOutput/KonekebaOutput_Data/globalgamemanagers",
            "StudioOutput/KonekebaOutput_Data/Managed/Assembly-CSharp.dll"
        };

        // Every file holds the text. The version fits the content unless another one is given.
        string Pack(string text, string extra = null, string without = null, string empty = null, string version = null)
        {
            var names = Needed.Append("StudioOutput/Data/Player.dll").Where(n => n != without && (extra != "half" || !n.StartsWith("StudioOutput"))).ToList();
            if (extra != null && extra != "half") names.Add(extra);
            string source = Path.Combine(dir, "source");
            foreach (var name in names)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(source, name)));
                File.WriteAllText(Path.Combine(source, name), name == empty ? "" : text);
            }
            version ??= StudioSetup.Digest(source, names);
            File.Delete(zip);
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("version.txt").Open())) writer.Write(version);
                foreach (var name in names) archive.CreateEntryFromFile(Path.Combine(source, name), name);
            }
            Directory.Delete(source, true);
            return version;
        }

        string Worker => File.ReadAllText(Path.Combine(root, "StudioFace/bin/StudioFace.exe"));
        string Player => File.ReadAllText(Path.Combine(root, "StudioOutput/Data/Player.dll"));

        [Test]
        public void ProgramsArePutInPlaceOnceAndReplacedByANewerPackage()
        {
            Pack("one");
            Assert.True(StudioSetup.Install(zip, root));
            Assert.AreEqual("one", Worker);
            Assert.AreEqual("one", Player);
            Assert.False(StudioSetup.Install(zip, root));
            File.WriteAllText(Path.Combine(root, "StudioFace/bin/old.txt"), "");
            Pack("two");
            Assert.True(StudioSetup.Install(zip, root));
            Assert.AreEqual("two", Worker);
            Assert.AreEqual("two", Player);
            Assert.False(File.Exists(Path.Combine(root, "StudioFace/bin/old.txt")));
            Assert.AreEqual("mine", File.ReadAllText(Path.Combine(root, "StudioFace/daily.json")));
            Assert.False(Directory.Exists(Path.Combine(root, "StudioPrograms.tmp")));
            // Deleted by hand: the same package brings them back.
            Directory.Delete(Path.Combine(root, "StudioOutput"), true);
            Assert.True(StudioSetup.Install(zip, root));
            Assert.AreEqual("two", Player);
        }

        [Test]
        public void ProgramsInUseStayAsTheyWere()
        {
            Pack("one");
            StudioSetup.Install(zip, root);
            Pack("two");
            using (File.Open(Path.Combine(root, "StudioOutput/Data/Player.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.That(() => StudioSetup.Install(zip, root), Throws.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());
            Assert.AreEqual("one", Worker, "Both belong together");
            Assert.AreEqual("one", Player);
            Assert.True(StudioSetup.Install(zip, root));
            Assert.AreEqual("two", Worker);
        }

        // The new player cannot be placed, and the new worker cannot be taken away again.
        [TestCase(false)]
        [TestCase(true)]
        public void ProgramsFromBeforeSurviveAFailedReturn(bool damaged)
        {
            Pack("one");
            StudioSetup.Install(zip, root);
            Pack("two");
            int moves = 0;
            void Broken(string from, string to)
            {
                if (++moves > 3) throw new IOException("Synthetic");
                Directory.Move(from, to);
            }
            LogAssert.Expect(LogType.Exception, new Regex("Synthetic"));
            Assert.Throws<IOException>(() => StudioSetup.Install(zip, root, Broken));
            string mark = Path.Combine(root, "StudioPrograms.txt"), backup = Path.Combine(root, "StudioPrograms.old");
            Assert.False(File.Exists(mark), "A mixture is not an installed version");
            Assert.AreEqual("one", File.ReadAllText(Path.Combine(backup, "StudioFace/bin/StudioFace.exe")));
            Assert.AreEqual("one", File.ReadAllText(Path.Combine(backup, "StudioOutput/Data/Player.dll")));
            // Still blocked: nothing is lost by trying.
            Assert.Throws<IOException>(() => StudioSetup.Install(zip, root, (from, to) => throw new IOException("Synthetic")));
            Assert.AreEqual("one", File.ReadAllText(Path.Combine(backup, "StudioOutput/Data/Player.dll")));
            if (damaged)
            {
                // The old programs return even when the package itself is damaged.
                Pack("three", "half");
                Assert.Throws<InvalidDataException>(() => StudioSetup.Install(zip, root));
                Assert.AreEqual("one", Worker);
                Assert.AreEqual("one", Player);
            }
            Pack("two");
            Assert.True(StudioSetup.Install(zip, root));
            Assert.AreEqual("two", Worker);
            Assert.AreEqual("two", Player);
            Assert.False(Directory.Exists(backup));
            Assert.AreEqual("mine", File.ReadAllText(Path.Combine(root, "StudioFace/daily.json")));
        }

        // Neither an archive cut short nor one without a version keeps the old programs from returning.
        [Test]
        public void AnInterruptedUpdateIsUndoneWithoutAReadablePackage([Values(false, true)] bool noVersion)
        {
            Pack("one");
            StudioSetup.Install(zip, root);
            File.Delete(Path.Combine(root, "StudioPrograms.txt"));
            Directory.CreateDirectory(Path.Combine(root, "StudioPrograms.old"));
            Directory.Move(Path.Combine(root, "StudioOutput"), Path.Combine(root, "StudioPrograms.old/StudioOutput"));
            File.Delete(zip);
            if (noVersion) ZipFile.Open(zip, ZipArchiveMode.Create).Dispose();
            else File.WriteAllText(zip, "PK cut short");
            Assert.Throws<InvalidDataException>(() => StudioSetup.Install(zip, root));
            Assert.AreEqual("one", Worker);
            Assert.AreEqual("one", Player);
            Assert.False(Directory.Exists(Path.Combine(root, "StudioPrograms.old")));
        }

        [TestCaseSource(nameof(Needed))]
        public void AMissingFileIsRefusedInAPackageAndRepairedInThePrograms(string name)
        {
            Pack("one");
            StudioSetup.Install(zip, root);
            Pack("two", without: name);
            Assert.Throws<InvalidDataException>(() => StudioSetup.Install(zip, root));
            Pack("two", empty: name);
            Assert.Throws<InvalidDataException>(() => StudioSetup.Install(zip, root));
            Assert.AreEqual("one", Worker);
            Assert.AreEqual("one", File.ReadAllText(Path.Combine(root, name)));
            Pack("one");
            Assert.False(StudioSetup.Install(zip, root));
            File.Delete(Path.Combine(root, name));
            Assert.True(StudioSetup.Install(zip, root));
            Assert.AreEqual("one", File.ReadAllText(Path.Combine(root, name)));
        }

        // The same name and length, but not what the package was made with.
        [Test]
        public void ChangedContentIsRefusedAndTheOldProgramsStay()
        {
            string old = Pack("one");
            StudioSetup.Install(zip, root);
            Pack("owt", version: Pack("two"));
            Assert.Throws<InvalidDataException>(() => StudioSetup.Install(zip, root));
            Assert.AreEqual("one", Worker);
            Assert.AreEqual("one", Player);
            Assert.AreEqual(old, File.ReadAllText(Path.Combine(root, "StudioPrograms.txt")));
        }

        // As a virus scanner does, after the move itself went well.
        [TestCase("StudioFace/bin/StudioFace.exe", 2)]
        [TestCase("StudioOutput/KonekebaOutput.exe", 4)]
        public void AProgramTakenAwayDuringTheUpdateBringsTheOldOnesBack(string name, int after)
        {
            Pack("one");
            StudioSetup.Install(zip, root);
            Pack("two");
            int moves = 0;
            void Taken(string from, string to)
            {
                Directory.Move(from, to);
                if (++moves == after) File.Delete(Path.Combine(root, name));
            }
            Assert.Throws<IOException>(() => StudioSetup.Install(zip, root, Taken));
            Assert.AreEqual("one", Worker);
            Assert.AreEqual("one", Player);
            Assert.AreEqual("one", File.ReadAllText(Path.Combine(root, name)));
            Assert.True(StudioSetup.Install(zip, root));
            Assert.AreEqual("two", File.ReadAllText(Path.Combine(root, name)));
        }

        [Test]
        public void AThoroughCheckFindsChangedContentAndAnIncompletePackage()
        {
            string version = Pack("one");
            StudioSetup.Install(zip, root);
            Assert.False(StudioSetup.Install(zip, root, thorough: true));
            File.WriteAllText(Path.Combine(root, "StudioOutput/Data/Player.dll"), "eno");
            Assert.False(StudioSetup.Install(zip, root), "The quick check goes by the length");
            Assert.True(StudioSetup.Install(zip, root, thorough: true));
            Assert.AreEqual("one", Player);
            // Not one of the files that are always needed.
            Pack("one", without: "StudioOutput/Data/Player.dll", version: version);
            Assert.Throws<InvalidDataException>(() => StudioSetup.Install(zip, root, thorough: true));
            Assert.AreEqual("one", Player);
        }

        [Test]
        public void AProgramCutShortIsRepairedByTheSamePackage()
        {
            Pack("one");
            StudioSetup.Install(zip, root);
            File.WriteAllText(Path.Combine(root, "StudioFace/bin/StudioFace.exe"), "");
            Assert.True(StudioSetup.Install(zip, root));
            Assert.AreEqual("one", Worker);
        }

        [Test]
        public void AnIncompletePackageOfTheSameVersionIsNotTakenAsInstalled()
        {
            string version = Pack("one");
            StudioSetup.Install(zip, root);
            File.Delete(Path.Combine(root, Needed[0]));
            Pack("one", without: Needed[0], version: version);
            Assert.Throws<InvalidDataException>(() => StudioSetup.Install(zip, root));
        }

        [Test]
        public void AnInterruptedUpdateIsUndoneWithoutAnyPackage()
        {
            Assert.False(StudioSetup.Recover(root));
            Pack("one");
            StudioSetup.Install(zip, root);
            Assert.False(StudioSetup.Recover(root));
            File.Delete(zip);
            File.Delete(Path.Combine(root, "StudioPrograms.txt"));
            Directory.CreateDirectory(Path.Combine(root, "StudioPrograms.old"));
            Directory.Move(Path.Combine(root, "StudioOutput"), Path.Combine(root, "StudioPrograms.old/StudioOutput"));
            Assert.True(StudioSetup.Recover(root));
            Assert.AreEqual("one", Player);
            Assert.False(Directory.Exists(Path.Combine(root, "StudioPrograms.old")));
        }

        [Test]
        public void ABackupThatCouldNotBeDeletedIsNotPutBack()
        {
            Pack("two");
            StudioSetup.Install(zip, root);
            string left = Path.Combine(root, "StudioPrograms.old/StudioOutput/Data");
            Directory.CreateDirectory(left);
            File.WriteAllText(Path.Combine(left, "Player.dll"), "one");
            Assert.False(StudioSetup.Install(zip, root));
            Assert.AreEqual("two", Player);
            Assert.False(Directory.Exists(Path.Combine(root, "StudioPrograms.old")));
        }

        [TestCase("StudioFace/daily.json")]
        [TestCase("StudioOutput/../StudioFace/daily.json")]
        [TestCase("half")]
        public void ADamagedOrForeignArchiveChangesNothing(string extra)
        {
            Pack("one", extra);
            Assert.Throws<InvalidDataException>(() => StudioSetup.Install(zip, root));
            Assert.AreEqual("mine", File.ReadAllText(Path.Combine(root, "StudioFace/daily.json")));
            Assert.False(Directory.Exists(Path.Combine(root, "StudioOutput")));
        }
    }
}
