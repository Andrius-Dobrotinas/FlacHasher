using NUnit.Framework;
using System;

namespace Andy.Cmd.Parameter
{
    public class ValueRangeAttribute_Tests
    {
        [TestCase(-1, 10, -1)]
        [TestCase(-1, 10, 0)]
        [TestCase(-1, 10, 10)]
        [TestCase(5, 5, 5)]
        public void When_ValueIs_WithinRange_IncludingTheBounds__Must_NotThrow(int min, int max, int value)
        {
            var target = new ValueRangeAttribute(min, max);

            Assert.DoesNotThrow(() => target.Validate(value, "param"));
        }

        [TestCase(-1, 10, -2)]
        [TestCase(-1, 10, 11)]
        [TestCase(5, 5, 4)]
        [TestCase(5, 5, 6)]
        public void When_ValueIs_OutsideRange__Must_Throw_NamingTheParameter(int min, int max, int value)
        {
            var target = new ValueRangeAttribute(min, max);

            var ex = Assert.Throws<ParameterValueException>(() => target.Validate(value, "param"));

            Assert.AreEqual("param", ex.ParameterName);
        }

        [Test]
        public void When_MinIsGreaterThan_Max__Must_Throw()
        {
            Assert.Throws<ArgumentException>(() => new ValueRangeAttribute(5, 4));
        }
    }
}
