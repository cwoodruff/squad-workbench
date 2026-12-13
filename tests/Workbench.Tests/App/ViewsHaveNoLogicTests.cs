using System.CodeDom.Compiler;
using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Workbench.App.Views;

namespace Workbench.Tests.App;

/// <summary>
/// WB-029 acceptance: no view contains business logic. A view is markup plus a code-behind
/// whose only code is a parameterless constructor that calls <c>InitializeComponent</c>.
/// Everything else (event handlers, properties, services, state) belongs in a view model.
/// </summary>
public sealed class ViewsHaveNoLogicTests
{
    private const BindingFlags Declared =
        BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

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
        Assert.Contains(violations, violation => violation.Contains("constructor", StringComparison.Ordinal));
    }

    /// <summary>Views are the Avalonia controls in the app's Views namespace.</summary>
    private static IEnumerable<Type> ViewTypes(Assembly app) =>
        app.GetTypes()
            .Where(type => type.Namespace == "Workbench.App.Views"
                && typeof(Control).IsAssignableFrom(type)
                && type.GetCustomAttribute<CompilerGeneratedAttribute>() is null);

    private static List<string> Violations(Type view)
    {
        var violations = new List<string>();

        foreach (var constructor in view.GetConstructors(Declared))
        {
            if (constructor.GetParameters().Length != 0)
            {
                violations.Add($"constructor({string.Join(", ", constructor.GetParameters().Select(parameter => parameter.ParameterType.Name))})");
            }
        }

        foreach (var method in view.GetMethods(Declared))
        {
            if (method.Name == "InitializeComponent" || IsGenerated(method))
            {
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
            if (typeof(Control).IsAssignableFrom(field.FieldType) || IsGenerated(field))
            {
                continue;
            }

            violations.Add($"field {field.Name}");
        }

        foreach (var declaredEvent in view.GetEvents(Declared))
        {
            violations.Add($"event {declaredEvent.Name}");
        }

        return violations;
    }

    /// <summary>Members the XAML compiler or the C# compiler wrote, which are not view code.</summary>
    private static bool IsGenerated(MemberInfo member) =>
        member.Name.StartsWith('!')
        || member.Name.StartsWith('<')
        || member.GetCustomAttribute<CompilerGeneratedAttribute>() is not null
        || member.GetCustomAttribute<GeneratedCodeAttribute>() is not null;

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
}
