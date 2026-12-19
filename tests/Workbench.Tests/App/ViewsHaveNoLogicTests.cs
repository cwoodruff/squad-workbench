using System.CodeDom.Compiler;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Workbench.App.ViewModels;
using Workbench.App.Views;

namespace Workbench.Tests.App;

/// <summary>
/// WB-029 acceptance: no view contains business logic. A view is markup plus a code-behind
/// whose only code is a parameterless constructor that calls <c>InitializeComponent</c> and
/// nothing else. Everything else (event handlers, lambdas, properties, services, state, a
/// DataContext the view builds itself) belongs in a view model.
/// </summary>
/// <remarks>
/// The constructor body is read as IL: the only instructions allowed are loading <c>this</c>,
/// integer constants (the generated <c>InitializeComponent</c> takes a <c>bool</c>), the base
/// constructor call and the <c>InitializeComponent</c> call. Members the C# compiler generates
/// for view code (lambda bodies, closure classes) are flagged like any other member. Only the
/// XAML compiler's members are skipped: their names start with <c>!</c> or contain control
/// characters, which C# cannot write, and <c>InitializeComponent</c>, which must carry the Avalonia generator's
/// <see cref="GeneratedCodeAttribute"/>.
/// </remarks>
public sealed class ViewsHaveNoLogicTests
{
    private const BindingFlags Declared =
        BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(opCode => opCode.Value);

    public static TheoryData<string> Views =>
    [
        .. ViewTypes(typeof(MainWindow).Assembly).Select(type => type.FullName!),
    ];

    [Fact]
    public void EveryViewIsChecked()
    {
        var names = ViewTypes(typeof(MainWindow).Assembly).Select(type => type.Name).ToHashSet(StringComparer.Ordinal);

        Assert.Superset(
            new HashSet<string>(StringComparer.Ordinal) { "MainWindow", "SessionsView", "NeedsYouView", "SettingsView", "DoctorView" },
            names);
    }

    [Theory]
    [MemberData(nameof(Views))]
    public void ViewCodeBehindOnlyInitializesComponents(string viewTypeName)
    {
        var type = typeof(MainWindow).Assembly.GetType(viewTypeName, throwOnError: true)!;

        var violations = Violations(type);

        Assert.True(violations.Count == 0, $"{type.Name} has code beyond InitializeComponent: {string.Join(", ", violations)}");
    }

    /// <summary>Positive control: a view with a handler, a property, state and an injected service is flagged.</summary>
    [Fact]
    public void ViewWithLogicIsFlagged()
    {
        var violations = Violations(typeof(ViewWithLogic));

        Assert.Contains(violations, violation => violation.Contains("OnClick", StringComparison.Ordinal));
        Assert.Contains(violations, violation => violation.Contains("Count", StringComparison.Ordinal));
        Assert.Contains(violations, violation => violation.Contains("_clicks", StringComparison.Ordinal));
        Assert.Contains(violations, violation => violation.Contains("constructor(", StringComparison.Ordinal));
    }

    /// <summary>
    /// Positive control: logic in the parameterless constructor (an event lambda and a view model
    /// the view builds itself) is flagged, both in the constructor body and as the
    /// compiler-generated lambda method.
    /// </summary>
    [Fact]
    public void ConstructorLogicAndLambdasAreFlagged()
    {
        var violations = Violations(typeof(ViewWithConstructorLogic));

        Assert.Contains(violations, violation => violation.Contains("add_Loaded", StringComparison.Ordinal));
        Assert.Contains(violations, violation => violation.Contains("set_DataContext", StringComparison.Ordinal));
        Assert.Contains(violations, violation => violation.Contains($"newobj {nameof(SettingsViewModel)}", StringComparison.Ordinal));
        Assert.Contains(violations, violation => violation.StartsWith("method <", StringComparison.Ordinal));
    }

    /// <summary>Positive control: a lambda that captures nothing lands in a nested closure class, which is flagged.</summary>
    [Fact]
    public void ClosureClassesAreFlagged()
    {
        var violations = Violations(typeof(ViewWithStaticLambda));

        Assert.Contains(violations, violation => violation.StartsWith("nested type <", StringComparison.Ordinal));
        Assert.Contains(violations, violation => violation.Contains("ldftn", StringComparison.Ordinal));
    }

    /// <summary>
    /// Positive control: a hand-written nested type is flagged even when it is named like the XAML
    /// compiler's closure, because only a <see cref="CompilerGeneratedAttribute"/> type is skipped.
    /// </summary>
    [Fact]
    public void HandWrittenTypeNamedLikeAXamlClosureIsFlagged()
    {
        var violations = Violations(typeof(ViewWithImpostorClosure));

        Assert.Contains(violations, violation => violation.Contains("XamlClosure_1", StringComparison.Ordinal));
    }

    /// <summary>Positive control: the bare constructor shape the views use passes.</summary>
    [Fact]
    public void ConstructorThatOnlyInitializesComponentsPasses()
    {
        var violations = Violations(typeof(ViewWithOnlyInitializeComponent));

        Assert.Empty(violations);
    }

    /// <summary>Views are the Avalonia controls in the app's Views namespace.</summary>
    private static IEnumerable<Type> ViewTypes(Assembly app) =>
        app.GetTypes()
            .Where(type => type.Namespace == "Workbench.App.Views"
                && !type.IsNested
                && typeof(Control).IsAssignableFrom(type));

    private static List<string> Violations(Type view)
    {
        var violations = new List<string>();

        foreach (var constructor in view.GetConstructors(Declared))
        {
            if (constructor.IsStatic)
            {
                violations.Add("static constructor");
                continue;
            }

            if (constructor.GetParameters().Length != 0)
            {
                violations.Add($"constructor({string.Join(", ", constructor.GetParameters().Select(parameter => parameter.ParameterType.Name))})");
                continue;
            }

            violations.AddRange(ConstructorBodyViolations(view, constructor));
        }

        foreach (var method in view.GetMethods(Declared))
        {
            if (IsXamlCompilerMember(method))
            {
                continue;
            }

            if (method.Name == "InitializeComponent")
            {
                if (method.GetCustomAttribute<GeneratedCodeAttribute>() is null)
                {
                    violations.Add("method InitializeComponent is not generated");
                }

                continue;
            }

            violations.Add($"method {method.Name}");
        }

        foreach (var property in view.GetProperties(Declared))
        {
            violations.Add($"property {property.Name}");
        }

        foreach (var field in view.GetFields(Declared))
        {
            // x:Name generates a field per named control. Anything else is state.
            if (IsXamlCompilerMember(field)
                || (typeof(Control).IsAssignableFrom(field.FieldType) && field.GetCustomAttribute<GeneratedCodeAttribute>() is not null))
            {
                continue;
            }

            violations.Add($"field {field.Name}");
        }

        foreach (var declaredEvent in view.GetEvents(Declared))
        {
            violations.Add($"event {declaredEvent.Name}");
        }

        foreach (var nested in view.GetNestedTypes(Declared))
        {
            if (!IsXamlCompilerMember(nested))
            {
                violations.Add($"nested type {nested.Name}");
            }
        }

        return violations;
    }

    /// <summary>
    /// Every instruction in a parameterless constructor other than <c>ldarg.0</c>, integer
    /// constants, <c>nop</c>, <c>ret</c>, the base constructor call and the
    /// <c>InitializeComponent</c> call.
    /// </summary>
    private static IEnumerable<string> ConstructorBodyViolations(Type view, ConstructorInfo constructor)
    {
        var il = constructor.GetMethodBody()?.GetILAsByteArray() ?? [];
        var module = constructor.Module;
        var genericTypeArguments = view.IsGenericType ? view.GetGenericArguments() : null;
        var position = 0;

        while (position < il.Length)
        {
            short value = il[position++];
            if (value == 0xFE)
            {
                value = unchecked((short)(0xFE00 | il[position++]));
            }

            var opCode = OpCodesByValue[value];
            var operandSize = OperandSize(opCode.OperandType, il, position);
            MemberInfo? target = null;
            if (opCode.OperandType is OperandType.InlineMethod or OperandType.InlineTok or OperandType.InlineField or OperandType.InlineType)
            {
                target = module.ResolveMember(BitConverter.ToInt32(il, position), genericTypeArguments, null);
            }

            position += operandSize;

            if (opCode == OpCodes.Nop || opCode == OpCodes.Ret || opCode == OpCodes.Ldarg_0 || IsIntegerConstant(opCode))
            {
                continue;
            }

            if (opCode == OpCodes.Call && target is MethodBase method && IsAllowedConstructorCall(view, method))
            {
                continue;
            }

            yield return target is null
                ? $"constructor body: {opCode.Name}"
                : $"constructor body: {opCode.Name} {Describe(target)}";
        }
    }

    private static bool IsAllowedConstructorCall(Type view, MethodBase method) =>
        (method is ConstructorInfo baseConstructor && baseConstructor.DeclaringType == view.BaseType && baseConstructor.GetParameters().Length == 0)
        || (method.Name == "InitializeComponent" && method.DeclaringType == view);

    private static bool IsIntegerConstant(OpCode opCode) =>
        opCode == OpCodes.Ldc_I4 || opCode == OpCodes.Ldc_I4_S || opCode == OpCodes.Ldc_I4_M1
        || opCode == OpCodes.Ldc_I4_0 || opCode == OpCodes.Ldc_I4_1 || opCode == OpCodes.Ldc_I4_2
        || opCode == OpCodes.Ldc_I4_3 || opCode == OpCodes.Ldc_I4_4 || opCode == OpCodes.Ldc_I4_5
        || opCode == OpCodes.Ldc_I4_6 || opCode == OpCodes.Ldc_I4_7 || opCode == OpCodes.Ldc_I4_8;

    private static string Describe(MemberInfo member) => member switch
    {
        ConstructorInfo constructor => constructor.DeclaringType?.Name ?? constructor.Name,
        Type type => type.Name,
        _ => $"{member.DeclaringType?.Name}.{member.Name}",
    };

    private static int OperandSize(OperandType operandType, byte[] il, int position) => operandType switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, position)),
        _ => 4,
    };

    /// <summary>
    /// Members the Avalonia XAML compiler writes: names that start with <c>!</c> (populate
    /// methods) or contain control characters (the nested type holding compiled DataTemplate
    /// builders). No C# identifier can contain either, so view code cannot hide behind this rule.
    /// The C# compiler's own names (<c>&lt;...&gt;</c>, for lambdas and closures) are not skipped.
    /// </summary>
    private static bool IsXamlCompilerMember(MemberInfo member) =>
        member.Name.StartsWith('!') || member.Name.Any(char.IsControl) || IsXamlClosure(member);

    /// <summary>
    /// Debug builds make the XAML compiler emit nested closure types (<c>XamlClosure_1</c>). They
    /// carry <see cref="CompilerGeneratedAttribute"/> but so do C# lambda closures, which must stay
    /// flagged, so a generated type is skipped only when its name is the XAML compiler's.
    /// </summary>
    private static bool IsXamlClosure(MemberInfo member) =>
        member is Type type
        && type.GetCustomAttribute<CompilerGeneratedAttribute>() is not null
        && type.Name.StartsWith("XamlClosure_", StringComparison.Ordinal);

    private sealed class ViewWithLogic : UserControl
    {
        private int _clicks;

        public ViewWithLogic(IServiceProvider services)
        {
            Tag = services;
        }

        public int Count => _clicks;

        private void OnClick(object? sender, EventArgs e) => _clicks++;
    }

    private sealed class ViewWithConstructorLogic : UserControl
    {
        public ViewWithConstructorLogic()
        {
            InitializeComponent();
            Loaded += (_, _) => Tag = "loaded";
            DataContext = new SettingsViewModel(new Workbench.Core.Notifications.NullNotificationService("test"), new AlwaysOnNotificationSetting());
        }

        [GeneratedCode("Avalonia.Generators.NameGenerator.InitializeComponentCodeGenerator", "test")]
        private void InitializeComponent()
        {
        }
    }

    private sealed class ViewWithStaticLambda : UserControl
    {
        public ViewWithStaticLambda()
        {
            InitializeComponent();
            Loaded += static (sender, _) => ((Control)sender!).Tag = "loaded";
        }

        [GeneratedCode("Avalonia.Generators.NameGenerator.InitializeComponentCodeGenerator", "test")]
        private void InitializeComponent()
        {
        }
    }

    private sealed class ViewWithImpostorClosure : UserControl
    {
        public ViewWithImpostorClosure() => InitializeComponent();

        [GeneratedCode("Avalonia.Generators.NameGenerator.InitializeComponentCodeGenerator", "test")]
        private void InitializeComponent()
        {
        }

        internal sealed class XamlClosure_1
        {
        }
    }

    private sealed class ViewWithOnlyInitializeComponent : UserControl
    {
        public ViewWithOnlyInitializeComponent() => InitializeComponent();

        [GeneratedCode("Avalonia.Generators.NameGenerator.InitializeComponentCodeGenerator", "test")]
        private void InitializeComponent()
        {
        }
    }
}

/// <summary>A notification setting that is always on, for views that only need one to exist.</summary>
internal sealed class AlwaysOnNotificationSetting : Workbench.App.Platform.INotificationSetting
{
    public bool IsOn => true;
}
