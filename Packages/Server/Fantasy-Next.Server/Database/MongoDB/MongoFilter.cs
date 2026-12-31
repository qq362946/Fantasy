using System.Collections;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.RegularExpressions;
using Fantasy.Entitas;
using MongoDB.Bson;

namespace Fantasy.Database;

/// <summary>
/// 把 Lambda 条件翻译成 Mongo 的过滤条件：自己遍历表达式树直接拼出 Bson，不经过驱动的 LINQ 翻译，不生成动态代码。
/// </summary>
/// <remarks>
/// 支持的写法：
///   比较      d.Level > 10、d.Name == name、10 &lt; d.Level（哪一边是字段都可以），和 null 比较
///   组合      &amp;&amp;、||、!
///   bool 字段  d.Online、!d.Online
///   字段      实体的成员、嵌套的成员（d.Position.X）、d.Id
///   值        常量、局部变量、字段和属性、方法调用的结果、数组（new[] { 1, 2 }）
///   包含      ids.Contains(d.Level)（字段的值在集合里）、d.Tags.Contains("a")（数组字段里有这个值）
///   字符串    d.Name.StartsWith("a")、EndsWith、Contains
/// 不支持的写法会抛出 NotSupportedException 并指出是哪一段，比如对字段做运算（d.Level + 1 > 5）：把运算挪到值那一边。
/// 字段名取自源码生成器生成的对照表，所以只能用会保存到数据库的成员；组件里的字段不能用 Lambda 表达，用原始条件 "_c.字段名"。
/// </remarks>
public static class MongoFilter
{
    /// <summary>
    /// 把条件翻译成过滤条件。
    /// </summary>
    public static BsonDocument Where<T>(Expression<Func<T, bool>> predicate) where T : Entity
    {
        if (predicate == null)
        {
            throw new ArgumentNullException(nameof(predicate));
        }

        return Translate(predicate.Body, predicate.Parameters[0]);
    }

    /// <summary>
    /// 一个成员在库里的字段名，用在排序和建索引上：MongoFilter.Field&lt;Role&gt;(d => d.Exp)。
    /// </summary>
    public static string Field<T>(Expression<Func<T, object>> member) where T : Entity
    {
        if (member == null)
        {
            throw new ArgumentNullException(nameof(member));
        }

        return IsField(member.Body, member.Parameters[0]) ? Path(member.Body) : throw Unsupported(member.Body, "expected a member of the entity");
    }

    private static BsonDocument Translate(Expression expression, ParameterExpression parameter)
    {
        switch (expression.NodeType)
        {
            case ExpressionType.AndAlso:
            case ExpressionType.OrElse:
            {
                var binary = (BinaryExpression)expression;
                return new BsonDocument(expression.NodeType == ExpressionType.AndAlso ? "$and" : "$or", new BsonArray { Translate(binary.Left, parameter), Translate(binary.Right, parameter) });
            }
            case ExpressionType.Not:
                return new BsonDocument("$nor", new BsonArray { Translate(((UnaryExpression)expression).Operand, parameter) });
            case ExpressionType.Equal:
                return Compare((BinaryExpression)expression, parameter, "$eq", "$eq");
            case ExpressionType.NotEqual:
                return Compare((BinaryExpression)expression, parameter, "$ne", "$ne");
            case ExpressionType.GreaterThan:
                return Compare((BinaryExpression)expression, parameter, "$gt", "$lt");
            case ExpressionType.GreaterThanOrEqual:
                return Compare((BinaryExpression)expression, parameter, "$gte", "$lte");
            case ExpressionType.LessThan:
                return Compare((BinaryExpression)expression, parameter, "$lt", "$gt");
            case ExpressionType.LessThanOrEqual:
                return Compare((BinaryExpression)expression, parameter, "$lte", "$gte");
            case ExpressionType.Call:
                return Call((MethodCallExpression)expression, parameter);
            case ExpressionType.Constant when ((ConstantExpression)expression).Value is true:
                // d => true：整个集合。
                return new BsonDocument();
        }

        // 单独一个 bool 字段：d.Online。
        if (expression.Type == typeof(bool) && IsField(expression, parameter))
        {
            return new BsonDocument(Path(expression), true);
        }

        throw Unsupported(expression, "see MongoFilter for what can be written");
    }

    // flipped：字段写在右边（10 < d.Level）时用的运算符。
    private static BsonDocument Compare(BinaryExpression binary, ParameterExpression parameter, string op, string flipped)
    {
        if (IsField(binary.Left, parameter) && !Uses(binary.Right, parameter))
        {
            return new BsonDocument(Path(binary.Left), new BsonDocument(op, ToBson(Evaluate(binary.Right))));
        }

        if (IsField(binary.Right, parameter) && !Uses(binary.Left, parameter))
        {
            return new BsonDocument(Path(binary.Right), new BsonDocument(flipped, ToBson(Evaluate(binary.Left))));
        }

        throw Unsupported(binary, "one side must be a member of the entity and the other a value that does not depend on the entity");
    }

    private static BsonDocument Call(MethodCallExpression call, ParameterExpression parameter)
    {
        var name = call.Method.Name;

        // 实例方法（list.Contains(x)、d.Name.StartsWith("a")）和扩展方法（Enumerable.Contains(list, x)）统一成"对象 + 一个参数"。
        var (target, argument) = call.Object != null && call.Arguments.Count == 1
            ? (call.Object, call.Arguments[0])
            : call.Object == null && call.Arguments.Count >= 2 && call.Arguments.Skip(2).All(static extra => extra is ConstantExpression { Value: null })
                ? (call.Arguments[0], call.Arguments[1])
                : (null, null);

        // 数组传给按 Span 定义的 Contains 时，编译器会包一层隐式转换。
        while (target is MethodCallExpression { Method.Name: "op_Implicit", Arguments.Count: 1 } conversion)
        {
            target = conversion.Arguments[0];
        }

        if (target != null && name is "Contains" or "StartsWith" or "EndsWith")
        {
            var isString = target.Type == typeof(string);

            if (IsField(target, parameter) && !Uses(argument, parameter))
            {
                var value = Evaluate(argument);

                if (!isString)
                {
                    // 数组字段里有这个值：Mongo 用等于就能匹配数组的元素。
                    return name == "Contains" ? new BsonDocument(Path(target), ToBson(value)) : throw Unsupported(call, "only Contains is supported on a collection");
                }

                if (value is not string text)
                {
                    throw Unsupported(call, "the argument must be a non-null string");
                }

                var pattern = Regex.Escape(text);
                return new BsonDocument(Path(target), new BsonRegularExpression(name == "StartsWith" ? "^" + pattern : name == "EndsWith" ? pattern + "$" : pattern));
            }

            // 字段的值在一个集合里：ids.Contains(d.Level)。
            if (name == "Contains" && !isString && IsField(argument, parameter) && !Uses(target, parameter) && Evaluate(target) is IEnumerable values)
            {
                return new BsonDocument(Path(argument), new BsonDocument("$in", ToBson(values)));
            }
        }

        throw Unsupported(call, "only Contains, StartsWith and EndsWith can be called in a query");
    }

    #region 字段

    private static Expression Strip(Expression expression)
    {
        while (expression is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } convert)
        {
            expression = convert.Operand;
        }

        return expression;
    }

    // 是不是"实体参数的成员"这种形状：d.Level、d.Position.X。
    private static bool IsField(Expression expression, ParameterExpression parameter)
    {
        expression = Strip(expression);

        while (expression is MemberExpression { Expression: not null } member)
        {
            expression = Strip(member.Expression);

            if (expression == parameter)
            {
                return true;
            }
        }

        return false;
    }

    private static string Path(Expression expression)
    {
        var member = (MemberExpression)Strip(expression);
        var parent = Strip(member.Expression);

        // int? 字段写成 d.Maybe.Value 时，Value 不是一层字段。
        if (member.Member.DeclaringType is { IsGenericType: true } type && type.GetGenericTypeDefinition() == typeof(Nullable<>))
        {
            return member.Member.Name == "Value" ? Path(parent) : throw Unsupported(expression, "compare the nullable member with null instead");
        }

        string name;

        if (member.Member.DeclaringType == typeof(Entity))
        {
            name = member.Member.Name == nameof(Entity.Id) ? "_id" : throw Unsupported(expression, "of the members of Entity only Id is saved");
        }
        else if (!EntityBson.TryGetName(member.Member, out name))
        {
            throw Unsupported(expression, $"{member.Member.DeclaringType?.Name}.{member.Member.Name} is not saved to the database");
        }

        return parent is ParameterExpression ? name : Path(parent) + "." + name;
    }

    private static bool Uses(Expression expression, ParameterExpression parameter)
    {
        var finder = new ParameterFinder(parameter);
        finder.Visit(expression);
        return finder.Found;
    }

    private sealed class ParameterFinder(ParameterExpression parameter) : ExpressionVisitor
    {
        public bool Found;

        protected override Expression VisitParameter(ParameterExpression node)
        {
            Found |= node == parameter;
            return node;
        }
    }

    #endregion

    #region 值

    // 算出条件里"值"那一边。不用 Expression.Compile：它在 AOT 下不可用；这里只做取值，不生成代码。
    private static object Evaluate(Expression expression)
    {
        switch (expression)
        {
            case ConstantExpression constant:
                return constant.Value;
            case MemberExpression member:
            {
                // 局部变量被 Lambda 捕获后是编译器生成的类上的字段。
                var target = member.Expression == null ? null : Evaluate(member.Expression);
                return member.Member switch
                {
                    FieldInfo field => field.GetValue(target),
                    PropertyInfo property => property.GetValue(target),
                    _ => throw Unsupported(expression, "compute the value into a local variable first")
                };
            }
            case UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } convert:
            {
                var value = Evaluate(convert.Operand);
                // 用户定义的转换要真的调用；内置的数值、枚举、可空转换不影响存进去的值，原样返回。
                return convert.Method == null ? value : convert.Method.Invoke(null, new[] { value });
            }
            case NewArrayExpression { NodeType: ExpressionType.NewArrayInit } array:
                return array.Expressions.Select(Evaluate).ToArray();
            case MethodCallExpression call:
                return call.Method.Invoke(call.Object == null ? null : Evaluate(call.Object), call.Arguments.Select(Evaluate).ToArray());
            default:
                throw Unsupported(expression, "compute the value into a local variable first");
        }
    }

    // 和生成的写入代码用同样的规则把值变成 Bson，这样才能和库里存的对上。
    private static BsonValue ToBson(object value)
    {
        switch (value)
        {
            case null: return BsonNull.Value;
            case bool v: return v;
            case string v: return v;
            case sbyte v: return (int)v;
            case byte v: return (int)v;
            case short v: return (int)v;
            case ushort v: return (int)v;
            case int v: return v;
            case char v: return (int)v;
            case uint v: return (long)v;
            case long v: return v;
            case ulong v: return unchecked((long)v);
            case float v: return (double)v;
            case double v: return v;
            case decimal v: return v;
            case DateTime v: return new BsonDateTime(BsonUtils.ToUniversalTime(v));
            case UInt128 v: return new BsonBinaryData(EntityBson.ToBytes(v));
            case Int128 v: return new BsonBinaryData(EntityBson.ToBytes((UInt128)v));
            case byte[] v: return new BsonBinaryData(v);
            case Enum v:
            {
                // 枚举按底层整数存：32 位以内的存成 Int32，更宽的存成 Int64。
                var code = v.GetTypeCode();
                // 三个分支分别写成 BsonValue：写成一个三元表达式的话 int 会被提升成 long。
                if (code == TypeCode.UInt64)
                {
                    return unchecked((long)Convert.ToUInt64(v));
                }

                return code is TypeCode.UInt32 or TypeCode.Int64 ? (BsonValue)Convert.ToInt64(v) : Convert.ToInt32(v);
            }
            case IEnumerable v:
            {
                var array = new BsonArray();

                foreach (var item in v)
                {
                    array.Add(ToBson(item));
                }

                return array;
            }
            default:
                throw new NotSupportedException($"A value of type {value.GetType().Name} cannot be used in a query");
        }
    }

    #endregion

    private static NotSupportedException Unsupported(Expression expression, string hint)
    {
        return new NotSupportedException($"Unsupported query expression '{expression}': {hint}");
    }
}
