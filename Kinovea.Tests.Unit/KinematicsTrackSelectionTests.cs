using System;
using System.Collections.Generic;
using Kinovea.ScreenManager;
using Xunit;

namespace Kinovea.Tests.Unit
{
    public class KinematicsTrackSelectionTests
    {
        [Fact]
        public void KeepsCurrentWhenStillPresent()
        {
            Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid();
            var tracks = new List<Guid> { a, b, c };

            int index = KinematicsPanel.SelectTrackIndex(tracks, b, id => id, id => true);

            Assert.Equal(1, index);
        }

        [Fact]
        public void KeepsCurrentEvenWithoutDataAndDoesNotScanAnyChannel()
        {
            Guid a = Guid.NewGuid(), b = Guid.NewGuid();
            var tracks = new List<Guid> { a, b };

            int index = KinematicsPanel.SelectTrackIndex(tracks, b, id => id,
                id => throw new InvalidOperationException("Unexpected channel lookup."));

            Assert.Equal(1, index);
        }

        [Fact]
        public void MissingTrackFallsBackToFirstUsableChannelAndStopsThere()
        {
            Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid();
            var tracks = new List<Guid> { a, b, c };
            var checkedTracks = new List<Guid>();

            int index = KinematicsPanel.SelectTrackIndex(tracks, Guid.NewGuid(), id => id, id =>
            {
                checkedTracks.Add(id);
                return id != a;
            });

            Assert.Equal(1, index);
            Assert.Equal(new[] { a, b }, checkedTracks);
        }

        [Fact]
        public void EmptyPreferenceDoesNotMatchAnEmptyTrackId()
        {
            Guid b = Guid.NewGuid();
            var tracks = new List<Guid> { Guid.Empty, b };

            int index = KinematicsPanel.SelectTrackIndex(tracks, Guid.Empty, id => id, id => id == b);

            Assert.Equal(1, index);
        }

        [Fact]
        public void FallsBackToFirstWhenNoneHasData()
        {
            var tracks = new List<Guid> { Guid.NewGuid(), Guid.NewGuid() };

            int index = KinematicsPanel.SelectTrackIndex(tracks, Guid.Empty, id => id, id => false);

            Assert.Equal(0, index);
        }

        [Fact]
        public void EmptyListReturnsMinusOne()
        {
            int index = KinematicsPanel.SelectTrackIndex(new List<Guid>(), Guid.NewGuid(), id => id, id => true);

            Assert.Equal(-1, index);
        }

        [Fact]
        public void NewTrackDoesNotStealSelection()
        {
            Guid current = Guid.NewGuid();
            var tracks = new List<Guid> { current, Guid.NewGuid(), Guid.NewGuid() };

            int index = KinematicsPanel.SelectTrackIndex(tracks, current, id => id, id => true);

            Assert.Equal(0, index);
        }

        [Fact]
        public void RejectsNullInputs()
        {
            var tracks = new List<Guid>();

            Assert.Throws<ArgumentNullException>(() => KinematicsPanel.SelectTrackIndex<Guid>(null, Guid.Empty, id => id, id => true));
            Assert.Throws<ArgumentNullException>(() => KinematicsPanel.SelectTrackIndex(tracks, Guid.Empty, null, id => true));
            Assert.Throws<ArgumentNullException>(() => KinematicsPanel.SelectTrackIndex(tracks, Guid.Empty, id => id, null));
        }

        [Fact]
        public void ChannelRequiresTwoFiniteSamples()
        {
            Assert.False(KinematicsPanel.HasEnoughSamples(Array.Empty<double>()));
            Assert.False(KinematicsPanel.HasEnoughSamples(new[] { double.NaN, -1.0, double.PositiveInfinity }));
            Assert.True(KinematicsPanel.HasEnoughSamples(new[] { -1.0, double.NegativeInfinity, 0.0 }));
        }
    }
}
