using System.IO;
using NUnit.Framework;
using reromanlee.BlockyMesher.Common.Coordinates;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Storage;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace reromanlee.BlockyMesher.Tests
{
    public class StorageTests
    {
        private TestBlocks _blocks;
        private BlockStorage _storage;

        [SetUp]
        public void SetUp()
        {
            _blocks = new TestBlocks();
            _storage = new BlockStorage(4, _blocks.Table.Blocks);
        }

        [TearDown]
        public void TearDown()
        {
            _storage.Dispose();
            _blocks.Dispose();
        }

        [Test]
        public void SectionIndexRoundTrips()
        {
            for (int index = 0; index < SectionGrid.Volume; index++)
            {
                Assert.AreEqual(index, SectionGrid.Index(SectionGrid.LocalPosition(index)));
            }
        }

        [Test]
        public void ColumnOfRoundsDownForNegativePositions()
        {
            Assert.AreEqual(new int2(0, 0), SectionGrid.ColumnOf(new int3(15, 0, 0)));
            Assert.AreEqual(new int2(1, 0), SectionGrid.ColumnOf(new int3(16, 0, 0)));
            Assert.AreEqual(new int2(-1, -2), SectionGrid.ColumnOf(new int3(-1, 0, -17)));
        }

        [Test]
        public void BlocksReadBackFromAnyColumn()
        {
            int3[] positions = { new int3(-20, 5, 33), new int3(0, 0, 0), new int3(15, 63, 15) };
            for (int index = 0; index < positions.Length; index++)
            {
                Assert.IsTrue(_storage.SetBlock(positions[index], TestBlocks.Stone, shouldCreateColumn: true).IsChanged);
            }
            for (int index = 0; index < positions.Length; index++)
            {
                Assert.AreEqual(TestBlocks.Stone, _storage.GetBlock(positions[index]));
            }
            Assert.AreEqual(TestBlocks.Air, _storage.GetBlock(new int3(1, 0, 0)));
        }

        [Test]
        public void BlocksOutsideTheWorldHeightAreIgnored()
        {
            Assert.IsFalse(_storage.SetBlock(new int3(0, _storage.HeightBlocks, 0), TestBlocks.Stone, shouldCreateColumn: true).IsChanged);
            Assert.IsFalse(_storage.SetBlock(new int3(0, -1, 0), TestBlocks.Stone, shouldCreateColumn: true).IsChanged);
            Assert.AreEqual(TestBlocks.Air, _storage.GetBlock(new int3(0, _storage.HeightBlocks, 0)));
        }

        [Test]
        public void MissingColumnsAreOnlyCreatedWhenAsked()
        {
            Assert.IsFalse(_storage.SetBlock(new int3(100, 0, 0), TestBlocks.Stone, shouldCreateColumn: false).IsChanged);
            Assert.AreEqual(0, _storage.ColumnCount);
            Assert.IsTrue(_storage.SetBlock(new int3(100, 0, 0), TestBlocks.Stone, shouldCreateColumn: true).IsChanged);
            Assert.AreEqual(1, _storage.ColumnCount);
        }

        [Test]
        public void UniformSectionsOnlyAllocateOnceMixed()
        {
            BlockColumn column = _storage.AddColumn(int2.zero);
            Assert.AreEqual(0, _storage.MixedSectionCount);

            _storage.SetBlock(new int3(3, 3, 3), TestBlocks.Stone, shouldCreateColumn: false);
            Assert.AreEqual(1, _storage.MixedSectionCount);

            _storage.SetBlock(new int3(3, 3, 3), TestBlocks.Air, shouldCreateColumn: false);
            Assert.IsTrue(_storage.TryCompact(column, 0));
            Assert.AreEqual(0, _storage.MixedSectionCount);
            Assert.AreEqual(1, _storage.PooledArrayCount);
        }

        [Test]
        public void SetBlockAndFillAutomaticallyCompactRestoredUniformSections()
        {
            _storage.SetBlock(new int3(2, 2, 2), TestBlocks.Stone, shouldCreateColumn: true);
            Assert.AreEqual(1, _storage.MixedSectionCount);

            _storage.SetBlock(new int3(2, 2, 2), TestBlocks.Air, shouldCreateColumn: false);
            Assert.AreEqual(0, _storage.MixedSectionCount, "breaking last non-air block must compact section automatically");

            _storage.Fill(new int3(0, 0, 0), new int3(16, 8, 16), TestBlocks.Stone, shouldCreateColumns: false);
            Assert.AreEqual(1, _storage.MixedSectionCount);
            _storage.Fill(new int3(0, 8, 0), new int3(16, 16, 16), TestBlocks.Stone, shouldCreateColumns: false);
            Assert.AreEqual(0, _storage.MixedSectionCount, "completing uniform section via partial Fill must compact automatically");
        }

        [Test]
        public void SkyStartFollowsTheHighestLightBlocker()
        {
            BlockColumn column = _storage.AddColumn(int2.zero);
            int ReadSkyStart() => column.SkyStartY[0];

            _storage.SetBlock(new int3(0, 10, 0), TestBlocks.Stone, false);
            Assert.AreEqual(11, ReadSkyStart());
            _storage.SetBlock(new int3(0, 5, 0), TestBlocks.Stone, false);
            Assert.AreEqual(11, ReadSkyStart());
            _storage.SetBlock(new int3(0, 20, 0), TestBlocks.Glass, false);
            Assert.AreEqual(11, ReadSkyStart(), "glass lets light through");
            _storage.SetBlock(new int3(0, 30, 0), TestBlocks.Leaves, false);
            Assert.AreEqual(31, ReadSkyStart(), "leaves block light");

            _storage.SetBlock(new int3(0, 30, 0), TestBlocks.Air, false);
            Assert.AreEqual(11, ReadSkyStart());
            _storage.SetBlock(new int3(0, 10, 0), TestBlocks.Air, false);
            Assert.AreEqual(6, ReadSkyStart());
            _storage.SetBlock(new int3(0, 5, 0), TestBlocks.Air, false);
            Assert.AreEqual(0, ReadSkyStart());
        }

        [Test]
        public void EditsReportHowTheSkyChanged()
        {
            _storage.AddColumn(int2.zero);
            BlockEditResult edit = _storage.SetBlock(new int3(2, 40, 2), TestBlocks.Stone, false);
            Assert.AreEqual(0, edit.PreviousSkyStartY);
            Assert.AreEqual(41, edit.CurrentSkyStartY);
        }

        [Test]
        public void FillingWholeSectionsKeepsThemUniform()
        {
            _storage.Fill(new int3(0, 0, 0), new int3(16, 32, 16), TestBlocks.Stone, shouldCreateColumns: true);
            Assert.AreEqual(0, _storage.MixedSectionCount);
            _storage.TryGetColumn(int2.zero, out BlockColumn column);
            Assert.AreEqual(TestBlocks.Stone, column.Sections[0].UniformId);
            Assert.AreEqual(TestBlocks.Stone, column.Sections[1].UniformId);
            Assert.AreEqual(32, column.SkyStartY[0]);
        }

        [Test]
        public void FillingPartOfASectionMixesIt()
        {
            _storage.Fill(new int3(-4, 2, -4), new int3(4, 6, 4), TestBlocks.Dirt, shouldCreateColumns: true);
            Assert.AreEqual(4, _storage.ColumnCount);
            Assert.AreEqual(4, _storage.MixedSectionCount);
            Assert.AreEqual(TestBlocks.Dirt, _storage.GetBlock(new int3(-4, 2, -4)));
            Assert.AreEqual(TestBlocks.Dirt, _storage.GetBlock(new int3(3, 5, 3)));
            Assert.AreEqual(TestBlocks.Air, _storage.GetBlock(new int3(4, 5, 3)));
            Assert.AreEqual(TestBlocks.Air, _storage.GetBlock(new int3(3, 6, 3)));
        }

        [Test]
        public void BoundedPoolsAndIdleTrimEnforceMemoryCeilings()
        {
            using (var bounded = new BlockStorage(4, _blocks.Table.Blocks, maxPooledColumnCount: 2, maxPooledSectionArrayCount: 3))
            {
                for (int columnX = 0; columnX < 5; columnX++)
                {
                    bounded.SetBlock(new int3(columnX * 16 + 1, 2, 1), TestBlocks.Stone, shouldCreateColumn: true);
                    bounded.SetBlock(new int3(columnX * 16 + 1, 20, 1), TestBlocks.Dirt, shouldCreateColumn: true);
                }
                for (int columnX = 0; columnX < 5; columnX++)
                {
                    bounded.RemoveColumn(new int2(columnX, 0));
                }
                Assert.LessOrEqual(bounded.PooledColumnCount, 2);
                Assert.LessOrEqual(bounded.PooledArrayCount, 3);

                bounded.TrimIdlePools(retainedColumnCount: 1, retainedArrayCount: 1);
                Assert.AreEqual(1, bounded.PooledColumnCount);
                Assert.AreEqual(1, bounded.PooledArrayCount);
            }
        }

        [Test]
        public void DirectCopyNeighborhoodCopiesExact32CubedWindow()
        {
            _storage.SetBlock(new int3(-8, 8, -8), TestBlocks.Water, shouldCreateColumn: true);
            _storage.SetBlock(new int3(-1, 20, 3), TestBlocks.Stone, shouldCreateColumn: true);
            _storage.SetBlock(new int3(16, 20, 3), TestBlocks.Glass, shouldCreateColumn: true);
            _storage.SetBlock(new int3(3, 32, 3), TestBlocks.Dirt, shouldCreateColumn: true);
            _storage.SetBlock(new int3(23, 39, 23), TestBlocks.RedLamp, shouldCreateColumn: true);

            using (var blocks = new NativeArray<ushort>(NeighborhoodGrid.Volume, Allocator.Temp))
            using (var skyStart = new NativeArray<byte>(NeighborhoodGrid.Area, Allocator.Temp))
            {
                _storage.CopyNeighborhood(int2.zero, 1, isSolidBelowWorld: false, blocks, skyStart);
                Assert.AreEqual(TestBlocks.Water, blocks[NeighborhoodGrid.Index(0, 0, 0)]);
                Assert.AreEqual(TestBlocks.Stone, blocks[NeighborhoodGrid.Index(7, 12, 11)]);
                Assert.AreEqual(TestBlocks.Glass, blocks[NeighborhoodGrid.Index(24, 12, 11)]);
                Assert.AreEqual(TestBlocks.Dirt, blocks[NeighborhoodGrid.Index(11, 24, 11)]);
                Assert.AreEqual(TestBlocks.RedLamp, blocks[NeighborhoodGrid.Index(31, 31, 31)]);
            }
        }

        [Test]
        public void EditJournalRejectsCorruptPayloadsAndRollsBackAtomically()
        {
            var journal = new EditJournal();
            _storage.SetBlock(new int3(2, 5, 2), TestBlocks.Stone, shouldCreateColumn: true);
            journal.RecordBlock(new int3(2, 5, 2), TestBlocks.Stone);

            byte[] valid = journal.Save(_storage);
            Assert.Greater(valid.Length, EditJournal.HeaderLengthBytes);

            // Flip a byte in payload to trigger CRC32 mismatch.
            byte[] badCrc = (byte[])valid.Clone();
            badCrc[badCrc.Length - 1] ^= 0xFF;
            Assert.Throws<InvalidDataException>(() => journal.Load(badCrc));
            Assert.AreEqual(1, journal.SectionCount, "existing journal entries must survive corrupt load");

            // Corrupt magic header.
            byte[] badMagic = (byte[])valid.Clone();
            badMagic[0] = 0x00;
            Assert.Throws<InvalidDataException>(() => journal.Load(badMagic));
            Assert.AreEqual(1, journal.SectionCount);

            // Truncated frame.
            byte[] truncated = new byte[valid.Length - 2];
            System.Array.Copy(valid, truncated, truncated.Length);
            Assert.Throws<InvalidDataException>(() => journal.Load(truncated));
            Assert.AreEqual(1, journal.SectionCount);

            // Stream serialization matches byte[] serialization byte-for-byte.
            using (var stream = new MemoryStream())
            {
                journal.SaveTo(_storage, stream);
                CollectionAssert.AreEqual(valid, stream.ToArray());
            }
        }

        [Test]
        public void BlockPatternCopyToUnpacksZeroAlloc()
        {
            ushort[] source = new ushort[2 * 3 * 4];
            for (int index = 0; index < source.Length; index++)
            {
                source[index] = (ushort)(index % 3 == 0 ? TestBlocks.Stone : TestBlocks.Dirt);
            }
            BlockPattern pattern = BlockPattern.Create(new Vector3Int(2, 3, 4), source);
            try
            {
                ushort[] destination = new ushort[source.Length];
                pattern.CopyTo(destination);
                CollectionAssert.AreEqual(source, destination);
            }
            finally
            {
                Object.DestroyImmediate(pattern);
            }
        }
    }
}
