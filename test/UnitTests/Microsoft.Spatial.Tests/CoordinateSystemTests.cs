//---------------------------------------------------------------------
// <copyright file="CoordinateSystemTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Microsoft.Spatial.Tests
{
    public class CoordinateSystemTests
    {
        private const CoordinateSystem.Topology Geography = CoordinateSystem.Topology.Geography;
        private const CoordinateSystem.Topology Geometry = CoordinateSystem.Topology.Geometry;

        [Fact]
        public void NotEqualToNull()
        {
            Assert.False(CoordinateSystem.DefaultGeometry.Equals(null));
        }

        [Fact]
        public void EqualWhenEverythingMatches()
        {
            Assert.Equal(Coords(), Coords());
        }

        [Fact]
        public void NotEqualWhenIdsDiffer()
        {
            Assert.NotEqual(Coords(epsgId: 1), Coords(epsgId: 2));
        }

        [Fact]
        public void NotEqualWhenFromDifferentTopologies()
        {
            Assert.NotEqual(Coords(topology: Geography), Coords(topology: Geometry));
        }

        [Fact]
        public void EqualWhenOnlyNameDiffers()
        {
            Assert.True(Coords(name:"funny name").Equals(Coords(name:"typical name")));
        }

        [Fact]
        public void EqualWhenSameInstance()
        {
            var testSubject = Coords();
            Assert.True(testSubject.Equals(testSubject));
        }

        [Fact]
        public void GeometryPropertyCaches()
        {
            Assert.Same(CoordinateSystem.Geometry(1), CoordinateSystem.Geometry(1));
        }

        [Fact]
        public void GeographyPropertyCaches()
        {
            Assert.Same(CoordinateSystem.Geography(1), CoordinateSystem.Geography(1));
        }

        [Fact]
        public void GeographyAndGeometyPropertiesReturnDifferentInstancesForSameId()
        {
            Assert.NotEqual(CoordinateSystem.Geography(1), CoordinateSystem.Geometry(1));
        }

        [Fact]
        public void ToWktImplementation()
        {
            Assert.Equal("SRID=1;", CoordinateSystem.Geography(1).ToWktId());
        }

        [Fact]
        public void ToStringImplementation()
        {
            Assert.Equal("GeographyCoordinateSystem(EpsgId=1)", CoordinateSystem.Geography(1).ToString());
        }

        [Fact]
        public void GetHashCodeImplementation()
        {
            Assert.Equal(1234, CoordinateSystem.Geography(1234).GetHashCode());
        }

        [Fact]
        public void NullableFactoriesReturnDefaultsAndExplicitIdsRemainTopologySpecific()
        {
            CoordinateSystem geography = CoordinateSystem.Geography(3857);
            CoordinateSystem geometry = CoordinateSystem.Geometry(3857);

            Assert.Same(CoordinateSystem.DefaultGeography, CoordinateSystem.Geography(null));
            Assert.Same(CoordinateSystem.DefaultGeometry, CoordinateSystem.Geometry(null));
            Assert.Same(CoordinateSystem.DefaultGeography, CoordinateSystem.Geography(4326));
            Assert.Same(CoordinateSystem.DefaultGeometry, CoordinateSystem.Geometry(0));
            Assert.NotSame(CoordinateSystem.DefaultGeography, CoordinateSystem.Geography(0));
            Assert.NotSame(CoordinateSystem.DefaultGeometry, CoordinateSystem.Geometry(4326));
            Assert.NotSame(geography, geometry);
            Assert.Equal(3857, geography.EpsgId);
            Assert.Equal(3857, geometry.EpsgId);
            GC.KeepAlive(geography);
            GC.KeepAlive(geometry);
        }

        [Fact]
        public void LiveCoordinateSystemsRemainCanonical()
        {
            int id = 710000001;
            CoordinateSystem first = CoordinateSystem.Geography(id);

            Assert.Same(first, CoordinateSystem.Geography(id));
            GC.KeepAlive(first);
        }

        [Fact]
        public void RepeatedLiveLookupDoesNotAllocate()
        {
            int id = 710000003;
            CoordinateSystem coordinateSystem = CoordinateSystem.Geography(id);
            CoordinateSystem.PruneDeadReferencesForTesting();
            for (int i = 0; i < 256; i++)
            {
                coordinateSystem = CoordinateSystem.Geography(id);
            }

            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();

            for (int i = 0; i < 10_000; i++)
            {
                coordinateSystem = CoordinateSystem.Geography(id);
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

            Assert.Equal(0, allocated);
            GC.KeepAlive(coordinateSystem);
        }

        [Fact]
        public async Task DeadCoordinateSystemsCanBeReplaced()
        {
            int id = 710000002;
            WeakReference<CoordinateSystem> oldReference = await Task.Run(() =>
            {
                CoordinateSystem coordinateSystem = CoordinateSystem.Geography(id);
                return new WeakReference<CoordinateSystem>(coordinateSystem);
            });
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);

            Assert.False(oldReference.TryGetTarget(out _));

            CoordinateSystem replacement = CoordinateSystem.Geography(id);
            Assert.Equal(id, replacement.EpsgId);
            Assert.True(CoordinateSystem.IsReferenceRegisteredForTesting(id, Geography));
            GC.KeepAlive(replacement);
        }

        [Fact]
        public async Task ReplacingDeadCoordinateSystemDoesNotGrowPruningRecords()
        {
            int id = 710000004;
            CoordinateSystem.PruneDeadReferencesForTesting();
            int recordsBeforeReplacements = CoordinateSystem.ReferenceRecordCountForTesting;

            for (int i = 0; i < 128; i++)
            {
                WeakReference<CoordinateSystem> oldReference = await Task.Run(() =>
                {
                    CoordinateSystem coordinateSystem = CoordinateSystem.Geography(id);
                    return new WeakReference<CoordinateSystem>(coordinateSystem);
                });
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
                GC.WaitForPendingFinalizers();
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);

                Assert.False(oldReference.TryGetTarget(out _));
                CoordinateSystem replacement = CoordinateSystem.Geography(id);
                Assert.True(CoordinateSystem.IsReferenceRegisteredForTesting(id, Geography));
                GC.KeepAlive(replacement);
                replacement = null;
            }

            Assert.Equal(
                CoordinateSystem.ReferenceCountForTesting,
                CoordinateSystem.ReferenceRecordCountForTesting);
            Assert.True(CoordinateSystem.ReferenceRecordCountForTesting <= recordsBeforeReplacements + 1);
        }

        [Fact]
        public async Task RemovedDeadCoordinateSystemCanBeAddedAgain()
        {
            int id = 710000005;
            WeakReference<CoordinateSystem> oldReference = await Task.Run(() =>
            {
            CoordinateSystem coordinateSystem = CoordinateSystem.Geography(id);
            return new WeakReference<CoordinateSystem>(coordinateSystem);
            });
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);

            Assert.False(oldReference.TryGetTarget(out _));
            Assert.True(CoordinateSystem.PruneDeadReferencesForTesting() >= 1);
            Assert.False(CoordinateSystem.IsReferenceRegisteredForTesting(id, Geography));

            CoordinateSystem replacement = CoordinateSystem.Geography(id);

            Assert.Equal(id, replacement.EpsgId);
            Assert.True(CoordinateSystem.IsReferenceRegisteredForTesting(id, Geography));
            GC.KeepAlive(replacement);
        }

        [Fact]
        public async Task DeadKeysArePruned()
        {
            int firstId = 710010000;
            int count = 300;
            WeakReference<CoordinateSystem>[] references = await Task.Run(() =>
            {
            CoordinateSystem[] coordinateSystems = new CoordinateSystem[count];
            WeakReference<CoordinateSystem>[] weakReferences = new WeakReference<CoordinateSystem>[count];
            for (int i = 0; i < count; i++)
            {
                CoordinateSystem coordinateSystem = CoordinateSystem.Geography(firstId + i);
                coordinateSystems[i] = coordinateSystem;
                weakReferences[i] = new WeakReference<CoordinateSystem>(coordinateSystem);
            }

            GC.KeepAlive(coordinateSystems);
            return weakReferences;
            });

            int entriesBeforeCollection = CoordinateSystem.ReferenceCountForTesting;
            int capacityBeforeCollection = CoordinateSystem.ReferenceCapacityForTesting;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            Assert.All(references, reference => Assert.False(reference.TryGetTarget(out _)));
            int removed = CoordinateSystem.PruneDeadReferencesForTesting();
            int entriesAfterCollection = CoordinateSystem.ReferenceCountForTesting;
            int capacityAfterCollection = CoordinateSystem.ReferenceCapacityForTesting;

            Assert.True(removed >= count);
            Assert.True(entriesAfterCollection <= entriesBeforeCollection - count);
            Assert.True(capacityAfterCollection < capacityBeforeCollection);
            for (int i = 0; i < count; i++)
            {
                Assert.False(CoordinateSystem.IsReferenceRegisteredForTesting(firstId + i, Geography));
            }
        }

        [Fact]
        public async Task RegistryAccessIncrementallyPrunesDeadKeys()
        {
            int firstId = 710015000;
            int count = 1024;
            CoordinateSystem.PruneDeadReferencesForTesting();
            int entriesBeforeCreation = CoordinateSystem.ReferenceCountForTesting;
            WeakReference<CoordinateSystem>[] references = await Task.Run(() =>
            {
                CoordinateSystem[] coordinateSystems = new CoordinateSystem[count];
                WeakReference<CoordinateSystem>[] weakReferences = new WeakReference<CoordinateSystem>[count];
                for (int i = 0; i < count; i++)
                {
                    CoordinateSystem coordinateSystem = CoordinateSystem.Geography(firstId + i);
                    coordinateSystems[i] = coordinateSystem;
                    weakReferences[i] = new WeakReference<CoordinateSystem>(coordinateSystem);
                }

                GC.KeepAlive(coordinateSystems);
                return weakReferences;
            });
            int capacityBeforePruning = CoordinateSystem.ReferenceCapacityForTesting;

            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            CoordinateSystem liveDefault = CoordinateSystem.DefaultGeography;
            for (int i = 0; i < 256; i++)
            {
                Assert.Same(liveDefault, CoordinateSystem.Geography(4326));
            }

            Assert.All(references, reference => Assert.False(reference.TryGetTarget(out _)));
            Assert.True(CoordinateSystem.ReferenceCountForTesting > entriesBeforeCreation);

            for (int i = 0; i < count * 8; i++)
            {
                Assert.Same(liveDefault, CoordinateSystem.Geography(4326));
            }

            Assert.True(CoordinateSystem.ReferenceCapacityForTesting < capacityBeforePruning);
            for (int i = 0; i < count; i++)
            {
                Assert.False(CoordinateSystem.IsReferenceRegisteredForTesting(firstId + i, Geography));
            }

            GC.KeepAlive(liveDefault);
        }

        [Fact]
        public async Task SustainedUniqueKeysDoNotOutpaceIncrementalPruning()
        {
            int firstId = 710017000;
            int batchSize = 64;
            CoordinateSystem.PruneDeadReferencesForTesting();
            int entriesBeforeCreation = CoordinateSystem.ReferenceCountForTesting;

            for (int batch = 0; batch < 16; batch++)
            {
                int batchFirstId = firstId + (batch * batchSize);
                await Task.Run(() =>
                {
                    CoordinateSystem[] coordinateSystems = new CoordinateSystem[batchSize];
                    for (int i = 0; i < batchSize; i++)
                    {
                        coordinateSystems[i] = CoordinateSystem.Geography(batchFirstId + i);
                    }

                    GC.KeepAlive(coordinateSystems);
                });
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
                GC.WaitForPendingFinalizers();
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            }

            Assert.True(
                CoordinateSystem.ReferenceCountForTesting <= entriesBeforeCreation + (batchSize * 2));
            Assert.Equal(
                CoordinateSystem.ReferenceCountForTesting,
                CoordinateSystem.ReferenceRecordCountForTesting);
        }

        [Fact]
        public void IdlePruneStopsAfterLiveOnlyRotation()
        {
            CoordinateSystem coordinateSystem = CoordinateSystem.Geography(710019002);
            Assert.True(CoordinateSystem.IsIdlePruneScheduledForTesting);

            int records = CoordinateSystem.ReferenceRecordCountForTesting;
            int callbacks = 0;
            while (CoordinateSystem.IsIdlePruneScheduledForTesting && callbacks < records + 2)
            {
                CoordinateSystem.PruneIdleReferencesForTesting();
                callbacks++;
            }

            Assert.False(CoordinateSystem.IsIdlePruneScheduledForTesting);
            GC.KeepAlive(coordinateSystem);
        }

        [Fact]
        public void DefaultsRemainStronglyRootedAfterPruning()
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            CoordinateSystem.PruneDeadReferencesForTesting();

            Assert.Same(CoordinateSystem.DefaultGeometry, CoordinateSystem.Geometry(0));
            Assert.Same(CoordinateSystem.DefaultGeography, CoordinateSystem.Geography(4326));
            Assert.True(CoordinateSystem.IsReferenceRegisteredForTesting(0, Geometry));
            Assert.True(CoordinateSystem.IsReferenceRegisteredForTesting(4326, Geography));
        }

        [Fact]
        public void OneAndMultipleDistinctIdentifiersHaveOneRecordPerRegistryEntry()
        {
            CoordinateSystem.PruneDeadReferencesForTesting();
            int entriesBeforeCreation = CoordinateSystem.ReferenceCountForTesting;
            CoordinateSystem one = CoordinateSystem.Geography(710018000);
            CoordinateSystem[] multiple =
            {
                CoordinateSystem.Geography(710018001),
                CoordinateSystem.Geography(710018002),
                CoordinateSystem.Geometry(710018001),
            };

            Assert.Equal(entriesBeforeCreation + 4, CoordinateSystem.ReferenceCountForTesting);
            Assert.Equal(
                CoordinateSystem.ReferenceCountForTesting,
                CoordinateSystem.ReferenceRecordCountForTesting);
            Assert.Same(one, CoordinateSystem.Geography(710018000));
            Assert.NotSame(multiple[0], multiple[2]);
            GC.KeepAlive(one);
            GC.KeepAlive(multiple);
        }

        [Fact]
        public async Task CollectedCoordinateSystemIsNotRootedWhileRegistryIsIdle()
        {
            int id = 710019000;
            WeakReference<CoordinateSystem> reference = await Task.Run(() =>
            {
                CoordinateSystem coordinateSystem = CoordinateSystem.Geography(id);
                return new WeakReference<CoordinateSystem>(coordinateSystem);
            });

            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);

            Assert.False(reference.TryGetTarget(out _));
        }

        [Fact]
        public async Task IdlePruneRemovesCollectedRegistryMetadataWithoutAnotherLookup()
        {
            int id = 710019001;
            WeakReference<CoordinateSystem> reference = await Task.Run(() =>
                new WeakReference<CoordinateSystem>(CoordinateSystem.Geography(id)));

            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            Assert.False(reference.TryGetTarget(out _));
            int records = CoordinateSystem.ReferenceRecordCountForTesting;
            for (int i = 0; i < records; i++)
            {
                CoordinateSystem.PruneIdleReferencesForTesting();
            }

            Assert.False(CoordinateSystem.IsReferenceRegisteredForTesting(id, Geography));
            Assert.Equal(
                CoordinateSystem.ReferenceCountForTesting,
                CoordinateSystem.ReferenceRecordCountForTesting);
        }

        [Fact]
        public void IdlePruneDefersWhileRegistryRemainsActive()
        {
            CoordinateSystem coordinateSystem = CoordinateSystem.Geography(710019003);
            for (int i = 0; i < 100; i++)
            {
                Assert.Same(coordinateSystem, CoordinateSystem.Geography(710019003));
            }

            CoordinateSystem.PruneIdleReferencesForTesting();

            Assert.True(CoordinateSystem.IsIdlePruneScheduledForTesting);
            GC.KeepAlive(coordinateSystem);
        }

        [Fact]
        public void ConcurrentLookupsReturnOneLiveInstance()
        {
            int id = 710020000;
            CoordinateSystem[] results = new CoordinateSystem[128];

            Parallel.For(0, results.Length, i => results[i] = CoordinateSystem.Geography(id));

            Assert.All(results, result => Assert.Same(results[0], result));
            GC.KeepAlive(results);
        }

        [Fact]
        public void ConcurrentDistinctLookupsPreserveTopologyAndKeys()
        {
            int firstId = 710030000;
            ConcurrentDictionary<Tuple<int, CoordinateSystem.Topology>, CoordinateSystem> results =
                new ConcurrentDictionary<Tuple<int, CoordinateSystem.Topology>, CoordinateSystem>();
            Parallel.For(0, 128, i =>
            {
                CoordinateSystem coordinateSystem = i % 2 == 0
                    ? CoordinateSystem.Geometry(firstId + i)
                    : CoordinateSystem.Geography(firstId + i);
                results.TryAdd(Tuple.Create(firstId + i, i % 2 == 0 ? Geometry : Geography), coordinateSystem);
            });

            Assert.All(results, result =>
            {
                Assert.Equal(result.Key.Item1, result.Value.EpsgId);
                Assert.True(result.Value.TopologyIs(result.Key.Item2));
            });
            Assert.Equal(128, results.Count);
            GC.KeepAlive(results);
        }

        [Fact]
        public void ArbitraryIntegerIdentifiersRemainAccepted()
        {
            Assert.Equal(int.MinValue, CoordinateSystem.Geometry(int.MinValue).EpsgId);
            Assert.Equal(int.MaxValue, CoordinateSystem.Geography(int.MaxValue).EpsgId);
            Assert.Equal(-123456789, CoordinateSystem.Geography(-123456789).EpsgId);
            Assert.Equal(987654321, CoordinateSystem.Geometry(987654321).EpsgId);
        }

        private static CoordinateSystem Coords(int epsgId = 99, string name = "usual name", CoordinateSystem.Topology topology = Geography)
        {
            return new CoordinateSystem(epsgId, name, topology);
        }
    }

}
