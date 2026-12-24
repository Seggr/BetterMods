using System.Collections.Generic;
using BetterMods.Licensing;
using Xunit;

namespace BetterMods.Tests
{
    public class LicenseReadingTests
    {
        private static LicenseReading Pages(params int[] documents)
        {
            List<LicensePage> pages = new List<LicensePage>();
            foreach (int document in documents) pages.Add(new LicensePage { Document = document, Heading = "text " + document });
            return new LicenseReading(pages);
        }

        [Fact]
        public void OneText_CanBeAcceptedOnceItIsOnScreen()
        {
            LicenseReading reading = Pages(0, 0, 0);
            Assert.False(reading.CanAccept);

            reading.Shown();
            Assert.True(reading.CanAccept);
            Assert.Empty(reading.Unopened());
        }

        [Fact]
        public void TwoTexts_NeedBothOpened()
        {
            LicenseReading reading = Pages(0, 0, 1, 1);
            reading.Shown();

            Assert.Equal(2, reading.Documents);
            Assert.False(reading.CanAccept);
            Assert.Equal("text 1", Assert.Single(reading.Unopened()));

            reading.Turn(1);
            reading.Shown();
            Assert.False(reading.CanAccept);

            reading.Open(1);
            Assert.False(reading.CanAccept);
            reading.Shown();
            Assert.Equal(2, reading.Page);
            Assert.True(reading.CanAccept);

            reading.Open(0);
            reading.Shown();
            Assert.Equal(0, reading.Page);
            Assert.True(reading.CanAccept);
        }

        [Fact]
        public void Turning_StaysInside()
        {
            LicenseReading reading = Pages(0, 1);
            reading.Turn(-1);
            Assert.Equal(0, reading.Page);
            reading.Turn(5);
            Assert.Equal(1, reading.Page);
        }
    }
}
