using System.Drawing;
using Kinovea.ScreenManager;
using Xunit;

namespace Kinovea.Tests.Unit
{
    public class PlanePlacementTests
    {
        private readonly PointF a = new PointF(0, 0);
        private readonly PointF b = new PointF(10, 0);
        private readonly PointF c = new PointF(10, 10);
        private readonly PointF d = new PointF(0, 10);

        [Fact]
        public void OnlyTheFourthClickReturnsAPlaneInImageCoordinates()
        {
            var placement = new PlanePlacement();
            var topRight = new PointF(9.25f, 1.5f);
            var bottomLeft = new PointF(-3.5f, 12.125f);

            Assert.Null(placement.Add(a, 10));
            Assert.Null(placement.Add(topRight, 10));
            Assert.Null(placement.Add(c, 10));
            Assert.Equal(new[] { a, topRight, c, bottomLeft }, placement.Add(bottomLeft, 10));
            Assert.False(placement.InProgress);
            Assert.Null(placement.Add(a, 10));
            Assert.Single(placement.Corners);
        }

        [Fact]
        public void CounterclockwiseClicksKeepTheFirstCorner()
        {
            var placement = new PlanePlacement();
            placement.Add(a, 10);
            placement.Add(d, 10);
            placement.Add(c, 10);

            Assert.Equal(new[] { a, b, c, d }, placement.Add(b, 10));
        }

        [Fact]
        public void DuplicateAndCollinearClicksDoNotConsumeACorner()
        {
            var placement = new PlanePlacement();
            placement.Add(a, 10);
            Assert.Null(placement.Add(a, 10));
            placement.Add(b, 10);
            Assert.Null(placement.Add(new PointF(20, 0), 10));
            Assert.Equal(new[] { a, b }, placement.Corners);
            placement.Add(c, 10);
            Assert.Equal(new[] { a, b, c, d }, placement.Add(d, 10));
        }

        [Fact]
        public void FractionalZoomDoesNotMakeCollinearClicksValid()
        {
            const float zoom = 1.5f;
            var placement = new PlanePlacement();
            placement.Add(new PointF(10 / zoom, 20 / zoom), 10);
            placement.Add(new PointF(20 / zoom, 30 / zoom), 10);
            placement.Add(new PointF(30 / zoom, 40 / zoom), 10);

            Assert.Equal(2, placement.Corners.Count);
            Assert.True(placement.CanAdd(new PointF(30 / zoom, 41 / zoom)));
        }

        [Theory]
        [InlineData(0, 0)]   // Duplicate.
        [InlineData(10, 5)]  // Collinear.
        [InlineData(7, 3)]   // Concave.
        [InlineData(5, -5)]  // Crossed edges.
        public void InvalidFourthCornerCanBeRetried(float x, float y)
        {
            var placement = new PlanePlacement();
            placement.Add(a, 10);
            placement.Add(b, 10);
            placement.Add(c, 10);

            var invalid = new PointF(x, y);
            Assert.False(placement.CanAdd(invalid));
            Assert.Null(placement.Add(invalid, 10));
            Assert.Equal(new[] { a, b, c }, placement.Corners);
            Assert.Equal(new[] { a, b, c, d }, placement.Add(d, 10));
        }

        [Fact]
        public void CancelAndFrameChangesDiscardOnlyUnfinishedInput()
        {
            var placement = new PlanePlacement();
            placement.Add(a, 10);
            placement.Add(b, 10);
            placement.Clear();
            Assert.Empty(placement.Corners);

            placement.Add(c, 10);
            placement.ChangeFrame(10);
            Assert.Single(placement.Corners);
            placement.ChangeFrame(11);
            Assert.Empty(placement.Corners);

            placement.Add(a, 11);
            placement.Add(b, 11);
            placement.Add(c, 11);
            Assert.Null(placement.Add(d, 12));
            Assert.Equal(new[] { d }, placement.Corners);
        }
    }
}
