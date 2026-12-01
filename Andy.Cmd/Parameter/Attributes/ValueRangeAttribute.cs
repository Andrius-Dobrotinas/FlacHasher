using System;

namespace Andy.Cmd.Parameter
{
    /// <summary>
    /// The inclusive range of values an integer parameter accepts.
    /// </summary>
    [AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
    public class ValueRangeAttribute : Attribute
    {
        public int Min { get; }
        public int Max { get; }

        public ValueRangeAttribute(int min, int max)
        {
            if (min > max)
                throw new ArgumentException($"{nameof(min)} ({min}) is greater than {nameof(max)} ({max})");

            Min = min;
            Max = max;
        }

        public bool IsInRange(int value) => value >= Min && value <= Max;

        /// <exception cref="ParameterValueException">The value is outside the range</exception>
        public void Validate(int value, string paramName)
        {
            if (!IsInRange(value))
                throw new ParameterValueException($"Has to be between {Min} and {Max}. Given: {value}", paramName);
        }
    }
}
