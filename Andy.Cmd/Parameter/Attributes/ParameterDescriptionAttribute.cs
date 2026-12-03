using System;
using System.Linq.Expressions;
using System.Reflection;

namespace Andy.Cmd.Parameter
{
    [AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
    public class ParameterDescriptionAttribute : Attribute
    {
        public string Name { get; }
        public string Description { get; }

        public ParameterDescriptionAttribute(string name, string description)
        {
            Name = name;
            Description = description;
        }

        /// <param name="description">With <paramref name="args"/>, a <see cref="string.Format(string, object[])"/> format. An attribute argument can't be an interpolated string with int constants in it, but it can take them as separate arguments</param>
        public ParameterDescriptionAttribute(string description, params object[] args)
        {
            Description = args.Length > 0 ? string.Format(description, args) : description;
        }

        public static string GetDescription<T>(Expression<Func<T, object>> propertySelector)
        {
            if (propertySelector == null)
                return null;

            var memberExpression = propertySelector.Body as MemberExpression;
            if (memberExpression == null && propertySelector.Body is UnaryExpression unaryExpression)
            {
                memberExpression = unaryExpression.Operand as MemberExpression;
            }

            if (memberExpression?.Member is PropertyInfo property)
            {
                var attribute = property.GetCustomAttribute<ParameterDescriptionAttribute>(false);
                return attribute?.Description;
            }

            return null;
        }
    }
}