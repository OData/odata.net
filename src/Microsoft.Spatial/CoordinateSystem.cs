//---------------------------------------------------------------------
// <copyright file="CoordinateSystem.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Threading;

namespace Microsoft.Spatial
{
    /// <summary>
    ///   Coordinate System Reference
    /// </summary>
    public class CoordinateSystem
    {
        /// <summary>
        ///   Default Geometry Reference
        /// </summary>
        public static readonly CoordinateSystem DefaultGeometry = new CoordinateSystem(0, "Unitless Plane", Topology.Geometry);

        /// <summary>
        ///   Default Geography Reference (SRID 4326, WGS84)
        /// </summary>
        public static readonly CoordinateSystem DefaultGeography = new CoordinateSystem(4326, "WGS84", Topology.Geography);

        /// <summary>
        ///   List of registered references
        /// </summary>
        private static readonly Dictionary<ValueTuple<int, Topology>, WeakReference<CoordinateSystem>> References;

        /// <summary>
        ///   Registry accesses between incremental pruning passes.
        /// </summary>
        private const int ReferencePruneInterval = 64;

        /// <summary>
        ///   Maximum number of pruning records inspected during one pruning pass.
        /// </summary>
        private const int ReferencePruneChecksPerPass = ReferencePruneInterval;

        /// <summary>
        ///   Delay before checking dead references without waiting for another registry access.
        /// </summary>
        private static readonly TimeSpan ReferenceIdlePruneDelay = TimeSpan.FromSeconds(30);

        /// <summary>
        ///   Short delay used to continue draining records after a cleanup pass removed entries.
        /// </summary>
        private static readonly TimeSpan ReferenceIdlePruneContinuationDelay = TimeSpan.FromMilliseconds(100);

        /// <summary>
        ///   A lock object for the References static dict
        /// </summary>
        private static readonly object referencesLock = new object();

        /// <summary>
        ///   One-shot timer that keeps cleanup moving after request-driven registry access becomes idle.
        /// </summary>
        private static readonly Timer ReferenceIdlePruneTimer =
            new Timer(PruneIdleReferences, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        /// <summary>
        ///   Weak references awaiting incremental liveness checks.
        /// </summary>
        private static readonly Queue<ReferenceRecord> ReferencePruneRecords = new Queue<ReferenceRecord>();

        /// <summary>
        ///   Whether an idle cleanup callback is currently scheduled.
        /// </summary>
        private static bool referenceIdlePruneScheduled;

        /// <summary>
        ///   Number of queue records still to inspect in the current idle cleanup rotation.
        /// </summary>
        private static int referenceIdlePruneRecordsRemaining;

        /// <summary>
        ///   Registry access generation used to defer idle cleanup until request activity becomes quiet.
        /// </summary>
        private static long referenceIdlePruneAccessVersion;

        /// <summary>
        ///   Registry access generation when the current idle callback was scheduled.
        /// </summary>
        private static long referenceIdlePruneAccessVersionAtSchedule;

        /// <summary>
        ///   Registry accesses since the previous incremental pruning pass.
        /// </summary>
        private static int referencesAccessedSincePrune;

        /// <summary>
        ///   The shape of the space that this coordinate system measures.
        /// </summary>
        private Topology topology;

        /// <summary>Initializes a static instance of the <see cref="Microsoft.Spatial.CoordinateSystem" /> class.</summary>
        [SuppressMessage("Microsoft.Performance", "CA1810", Justification = "Static Constructor required")]
        static CoordinateSystem()
        {
            References = new Dictionary<ValueTuple<int, Topology>, WeakReference<CoordinateSystem>>(EqualityComparer<ValueTuple<int, Topology>>.Default);
            AddRef(DefaultGeometry);
            AddRef(DefaultGeography);
        }

        /// <summary>Initializes a new instance of the <see cref="Microsoft.Spatial.CoordinateSystem" /> class.</summary>
        /// <param name = "epsgId">The coordinate system ID, according to the EPSG</param>
        /// <param name = "name">The Name of the system</param>
        /// <param name = "topology">The topology of this coordinate system</param>
        [SuppressMessage("Microsoft.Naming", "CA1704:IdentifiersShouldBeSpelledCorrectly", MessageId = "epsg", Justification = "This is not hungarian notation, but the widley accepted abreviation")]
        internal CoordinateSystem(int epsgId, string name, Topology topology)
        {
            this.topology = topology;
            this.EpsgId = epsgId;
            this.Name = name;
        }

        /// <summary>
        ///   The shapes of the spaces measured by coordinate systems.
        /// </summary>
        internal enum Topology
        {
            /// <summary>
            ///   Ellipsoidal coordinates
            /// </summary>
            Geography = 0,

            /// <summary>
            ///   Planar coordinates
            /// </summary>
            Geometry
        }

        /// <summary>Gets the coordinate system ID according to the EPSG, or NULL if this is not an EPSG coordinate system.</summary>
        /// <returns>The coordinate system ID according to the EPSG.</returns>
        [SuppressMessage("Microsoft.Naming", "CA1704:IdentifiersShouldBeSpelledCorrectly", MessageId = "Epsg", Justification = "This is not hungarian notation, but the widley accepted abreviation")]
        public int? EpsgId { get; internal set; }

        /// <summary>Gets the coordinate system Id, no matter what scheme is used.</summary>
        /// <returns>The coordinate system Id.</returns>
        public string Id
        {
            get { return EpsgId.Value.ToString(CultureInfo.InvariantCulture); }
        }

        /// <summary>Gets the Name of the Reference.</summary>
        /// <returns>The Name of the Reference.</returns>
        public string Name { get; internal set; }

        /// <summary>Gets or creates a Geography coordinate system with the ID, or the default if null is given.</summary>
        /// <returns>The coordinate system.</returns>
        /// <param name="epsgId">The coordinate system id, according to the EPSG. Null indicates the default should be returned.</param>
        [SuppressMessage("Microsoft.Naming", "CA1704:IdentifiersShouldBeSpelledCorrectly", MessageId = "epsg", Justification = "This is not hungarian notation, but the widley accepted abreviation")]
        public static CoordinateSystem Geography(int? epsgId)
        {
            return epsgId.HasValue ? GetOrCreate(epsgId.Value, Topology.Geography) : DefaultGeography;
        }

        /// <summary>Gets or creates a Geometry coordinate system with the ID, or the default if null is given.</summary>
        /// <returns>The coordinate system.</returns>
        /// <param name="epsgId">The coordinate system id, according to the EPSG. Null indicates the default should be returned.</param>
        [SuppressMessage("Microsoft.Naming", "CA1704:IdentifiersShouldBeSpelledCorrectly", MessageId = "epsg", Justification = "This is not hungarian notation, but the widley accepted abreviation")]
        public static CoordinateSystem Geometry(int? epsgId)
        {
            return epsgId.HasValue ? GetOrCreate(epsgId.Value, Topology.Geometry) : DefaultGeometry;
        }

        /// <summary>Displays the coordinate system for debugging.</summary>
        /// <returns>The coordinate system, for debugging.</returns>
        public override string ToString()
        {
            return FormattableString.Invariant($"{this.topology}CoordinateSystem(EpsgId={this.EpsgId})");
        }

        /// <summary>Displays a string that can be used with extended WKT.</summary>
        /// <returns>String representation in the form of SRID=#;</returns>
        [SuppressMessage("Microsoft.Naming", "CA1704:IdentifiersShouldBeSpelledCorrectly", MessageId = "Wkt", Justification = "This is not hungarian notation, but the widley accepted abreviation")]
        public string ToWktId()
        {
            return WellKnownTextConstants.WktSrid + WellKnownTextConstants.WktEquals + this.EpsgId + WellKnownTextConstants.WktSemiColon;
        }

        /// <summary>Indicates the Equals overload.</summary>
        /// <returns>True if equal.</returns>
        /// <param name="obj">The other CoordinateSystem.</param>
        public override bool Equals(object obj)
        {
            return this.Equals(obj as CoordinateSystem);
        }

        /// <summary>Indicates the Equals overload.</summary>
        /// <returns>True if equal.</returns>
        /// <param name="other">The other CoordinateSystem.</param>
        public bool Equals(CoordinateSystem other)
        {
            if (ReferenceEquals(null, other))
            {
                return false;
            }

            if (ReferenceEquals(this, other))
            {
                return true;
            }

            return Equals(other.topology, this.topology) && other.EpsgId.Equals(this.EpsgId);
        }

        /// <summary>Returns a hash code for this instance.</summary>
        /// <returns>A hash code for this instance, suitable for use in hashing algorithms and data structures like a hash table.</returns>
        public override int GetHashCode()
        {
            unchecked
            {
                return (this.topology.GetHashCode() * 397) ^ (this.EpsgId.HasValue ? this.EpsgId.Value : 0);
            }
        }

        /// <summary>
        ///   For tests only. Identifies whether the coordinate system is of the designated topology.
        /// </summary>
        /// <param name = "expected">The expected topology.</param>
        /// <returns>True if this coordinate system is of the expected topology.</returns>
        internal bool TopologyIs(Topology expected)
        {
            return this.topology == expected;
        }

        /// <summary>
        ///   For tests only. Gets the number of entries, including entries whose targets have been collected.
        /// </summary>
        internal static int ReferenceCountForTesting
        {
            get
            {
                lock (referencesLock)
                {
                    return References.Count;
                }
            }
        }

        /// <summary>
        ///   For tests only. Gets the current capacity of the coordinate system registry.
        /// </summary>
        internal static int ReferenceCapacityForTesting
        {
            get
            {
                lock (referencesLock)
                {
                    return References.EnsureCapacity(0);
                }
            }
        }

        /// <summary>
        ///   For tests only. Gets the number of queued pruning records.
        /// </summary>
        internal static int ReferenceRecordCountForTesting
        {
            get
            {
                lock (referencesLock)
                {
                    return ReferencePruneRecords.Count;
                }
            }
        }

        /// <summary>
        ///   For tests only. Determines whether idle registry cleanup is scheduled.
        /// </summary>
        internal static bool IsIdlePruneScheduledForTesting
        {
            get
            {
                lock (referencesLock)
                {
                    return referenceIdlePruneScheduled;
                }
            }
        }

        /// <summary>
        ///   For tests only. Determines whether a live coordinate system is registered.
        /// </summary>
        /// <param name="epsgId">The coordinate system ID.</param>
        /// <param name="topology">The coordinate system topology.</param>
        /// <returns>True if the registry contains a live coordinate system for the key.</returns>
        internal static bool IsReferenceRegisteredForTesting(int epsgId, Topology topology)
        {
            lock (referencesLock)
            {
                WeakReference<CoordinateSystem> reference;
                CoordinateSystem coordinateSystem;
                return References.TryGetValue(KeyFor(epsgId, topology), out reference)
                    && reference.TryGetTarget(out coordinateSystem);
            }
        }

        /// <summary>
        ///   For tests only. Removes all entries whose coordinate systems have been collected.
        /// </summary>
        /// <returns>The number of removed entries.</returns>
        internal static int PruneDeadReferencesForTesting()
        {
            lock (referencesLock)
            {
                return PruneDeadReferences();
            }
        }

        /// <summary>
        ///   For tests only. Runs the same bounded cleanup used by the idle timer callback.
        /// </summary>
        /// <returns>The number of dead registry entries removed.</returns>
        internal static int PruneIdleReferencesForTesting()
        {
            lock (referencesLock)
            {
                referenceIdlePruneScheduled = false;
                if (referenceIdlePruneAccessVersion != referenceIdlePruneAccessVersionAtSchedule)
                {
                    ScheduleReferenceIdlePrune();
                    return 0;
                }

                if (referenceIdlePruneRecordsRemaining <= 0)
                {
                    referenceIdlePruneRecordsRemaining = ReferencePruneRecords.Count;
                }

                int recordsToInspect = Math.Min(
                    referenceIdlePruneRecordsRemaining,
                    ReferencePruneChecksPerPass);
                int removed = PruneReferenceBatch(recordsToInspect, out int inspected);
                referenceIdlePruneRecordsRemaining = Math.Max(
                    0,
                    referenceIdlePruneRecordsRemaining - inspected);
                ContinueReferenceIdlePrune(removed);
                return removed;
            }
        }

        /// <summary>
        ///   Get or create a CoordinateSystem with ID
        /// </summary>
        /// <param name = "epsgId">The SRID</param>
        /// <param name = "topology">The topology.</param>
        /// <returns>
        ///   A CoordinateSystem object
        /// </returns>
        private static CoordinateSystem GetOrCreate(int epsgId, Topology topology)
        {
            CoordinateSystem r;
            lock (referencesLock)
            {
                ValueTuple<int, Topology> key = KeyFor(epsgId, topology);
                WeakReference<CoordinateSystem> reference;
                if (References.TryGetValue(key, out reference))
                {
                    if (reference.TryGetTarget(out r))
                    {
                        PruneReferencesIfNeeded();
                        return r;
                    }

                    r = new CoordinateSystem(epsgId, "ID " + epsgId.ToString(CultureInfo.InvariantCulture), topology);
                    reference.SetTarget(r);
                    PruneReferencesIfNeeded();
                }
                else
                {
                    r = new CoordinateSystem(epsgId, "ID " + epsgId.ToString(CultureInfo.InvariantCulture), topology);
                    AddRef(r);
                    PruneReferencesIfNeeded();
                }
            }

            return r;
        }

        /// <summary>
        ///   Remember this coordinate system in the references dictionary.
        /// </summary>
        /// <param name = "coords">The coords.</param>
        private static void AddRef(CoordinateSystem coords)
        {
            ValueTuple<int, Topology> key = KeyFor(coords.EpsgId.Value, coords.topology);
            WeakReference<CoordinateSystem> reference = new WeakReference<CoordinateSystem>(coords);
            References.Add(key, reference);

            ReferencePruneRecords.Enqueue(new ReferenceRecord(key, reference));
        }

        /// <summary>
        ///   Inspects a bounded number of records and removes dead current entries.
        /// </summary>
        private static void PruneReferencesIfNeeded()
        {
            referenceIdlePruneAccessVersion++;
            ScheduleReferenceIdlePrune();
            referencesAccessedSincePrune++;
            if (referencesAccessedSincePrune < ReferencePruneInterval)
            {
                return;
            }

            referencesAccessedSincePrune = 0;
            int removed = PruneReferenceBatch(ReferencePruneChecksPerPass, out _);
            if (removed > 0)
            {
                TrimReferencesIfNeeded(removed);
            }

            if (removed > 0)
            {
                ContinueReferenceIdlePrune(removed);
            }
        }

        /// <summary>
        ///   Removes entries whose targets are no longer reachable.
        /// </summary>
        /// <returns>The number of entries removed.</returns>
        private static int PruneDeadReferences()
        {
            int removed = 0;
            int recordsToInspect = ReferencePruneRecords.Count;
            for (int i = 0; i < recordsToInspect && ReferencePruneRecords.Count > 0; i++)
            {
                if (PruneNextReference())
                {
                    removed++;
                }
            }

            if (removed > 0)
            {
                References.TrimExcess();
                ReferencePruneRecords.TrimExcess();
            }

            referencesAccessedSincePrune = 0;
            return removed;
        }

        /// <summary>
        ///   Reclaims dead keys after access becomes idle.
        /// </summary>
        /// <param name="state">Unused timer state.</param>
        private static void PruneIdleReferences(object state)
        {
            lock (referencesLock)
            {
                referenceIdlePruneScheduled = false;
                if (referenceIdlePruneAccessVersion != referenceIdlePruneAccessVersionAtSchedule)
                {
                    ScheduleReferenceIdlePrune();
                    return;
                }

                int recordsToInspect = Math.Min(
                    referenceIdlePruneRecordsRemaining,
                    ReferencePruneChecksPerPass);
                int removed = PruneReferenceBatch(recordsToInspect, out int inspected);
                referenceIdlePruneRecordsRemaining = Math.Max(
                    0,
                    referenceIdlePruneRecordsRemaining - inspected);
                TrimReferencesIfNeeded(removed);
                ContinueReferenceIdlePrune(removed);
            }
        }

        /// <summary>
        ///   Inspects one bounded batch of weak registry records.
        /// </summary>
        /// <returns>The number of dead registry entries removed.</returns>
        private static int PruneReferenceBatch(int recordsToInspect, out int inspected)
        {
            int removed = 0;
            inspected = 0;
            for (int i = 0; i < recordsToInspect && ReferencePruneRecords.Count > 0; i++)
            {
                if (PruneNextReference())
                {
                    removed++;
                }

                inspected++;
            }

            return removed;
        }

        /// <summary>
        ///   Starts or extends one idle cleanup rotation after registry access.
        /// </summary>
        private static void ScheduleReferenceIdlePrune()
        {
            if (References.Count <= 2)
            {
                StopReferenceIdlePrune();
                return;
            }

            referenceIdlePruneRecordsRemaining = ReferencePruneRecords.Count;
            if (referenceIdlePruneScheduled)
            {
                return;
            }

            referenceIdlePruneScheduled = true;
            referenceIdlePruneAccessVersionAtSchedule = referenceIdlePruneAccessVersion;
            ReferenceIdlePruneTimer.Change(ReferenceIdlePruneDelay, Timeout.InfiniteTimeSpan);
        }

        /// <summary>
        ///   Continues a bounded idle rotation, then stops at a fully live-only registry.
        /// </summary>
        /// <param name="removed">The number of entries removed by the preceding batch.</param>
        private static void ContinueReferenceIdlePrune(int removed)
        {
            if (References.Count <= 2)
            {
                StopReferenceIdlePrune();
                return;
            }

            if (removed > 0)
            {
                referenceIdlePruneRecordsRemaining = ReferencePruneRecords.Count;
            }

            if (referenceIdlePruneRecordsRemaining <= 0)
            {
                StopReferenceIdlePrune();
                return;
            }

            referenceIdlePruneScheduled = true;
            referenceIdlePruneAccessVersionAtSchedule = referenceIdlePruneAccessVersion;
            ReferenceIdlePruneTimer.Change(
                ReferenceIdlePruneContinuationDelay,
                Timeout.InfiniteTimeSpan);
        }

        /// <summary>
        ///   Stops idle cleanup after one complete live-only rotation or default-only recovery.
        /// </summary>
        private static void StopReferenceIdlePrune()
        {
            referenceIdlePruneRecordsRemaining = 0;
            referenceIdlePruneScheduled = false;
            ReferenceIdlePruneTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        /// <summary>
        ///   Releases substantial excess registry capacity without trimming after small removals.
        /// </summary>
        private static void TrimReferencesIfNeeded(int removed)
        {
            if (removed == 0)
            {
                return;
            }

            int capacity = References.EnsureCapacity(0);
            if (capacity > 256 && capacity > References.Count * 4)
            {
                References.TrimExcess();
                ReferencePruneRecords.TrimExcess();
            }
        }

        /// <summary>
        ///   Inspects the next pruning record.
        /// </summary>
        /// <returns>True if the corresponding dictionary entry was removed.</returns>
        private static bool PruneNextReference()
        {
            ReferenceRecord record = ReferencePruneRecords.Dequeue();
            WeakReference<CoordinateSystem> currentReference;
            CoordinateSystem coordinateSystem;
            bool isCurrentReference = References.TryGetValue(record.Key, out currentReference)
                && object.ReferenceEquals(currentReference, record.Reference);

            if (!isCurrentReference)
            {
                return false;
            }

            if (record.Reference.TryGetTarget(out coordinateSystem))
            {
                ReferencePruneRecords.Enqueue(record);
                return false;
            }

            return References.Remove(record.Key);
        }

        /// <summary>
        ///   Gets the key for a coordinate system
        /// </summary>
        /// <param name = "epsgId">ID</param>
        /// <param name = "topology">topology</param>
        /// <returns>The key to use with the references dict.</returns>
        private static ValueTuple<int, Topology> KeyFor(int epsgId, Topology topology)
        {
            return new ValueTuple<int, Topology>(epsgId, topology);
        }

        /// <summary>
        ///   A bounded-bookkeeping record used to revisit weak registry entries.
        /// </summary>
        private readonly struct ReferenceRecord
        {
            /// <summary>
            ///   Initializes a new instance of the <see cref="ReferenceRecord"/> class.
            /// </summary>
            /// <param name="key">The registry key.</param>
            /// <param name="reference">The weak reference registered for the key.</param>
            internal ReferenceRecord(ValueTuple<int, Topology> key, WeakReference<CoordinateSystem> reference)
            {
                Key = key;
                Reference = reference;
            }

            /// <summary>
            ///   Gets the registry key.
            /// </summary>
            internal ValueTuple<int, Topology> Key { get; }

            /// <summary>
            ///   Gets the weak reference registered for the key.
            /// </summary>
            internal WeakReference<CoordinateSystem> Reference { get; }
        }
    }
}
