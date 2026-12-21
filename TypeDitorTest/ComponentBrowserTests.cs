using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using TypeD.Models;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TypeD;
using TypeD.Models.Data;
using TypeD.Models.Data.PropertyDefinitions;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Interfaces;
using TypeD.Models.Data.SettingContexts;
using TypeD.ViewModel;
using TypeDitor.View.Panels;
using TypeDitor.ViewModel.Panels;

namespace TypeDitorTest;

[Collection("Avalonia UI")]
public class ComponentBrowserTests
{
    [Fact]
    public async Task PropertiesShowPreviewWithoutChangingSavedValuesAndIgnoreStaleFrames()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(DockAutoHideTests.TestAppBuilder));
        await session.Dispatch(() =>
        {
            var assembly = typeof(TypeDInit).Assembly;
            object Create(string name) => Activator.CreateInstance(assembly.GetType("TypeD.Models." + name, true));
            var hooks = (IHookModel)Create("HookModel");
            var properties = (IPropertyModel)Create("PropertyModel");
            properties.Register(new Int32PropertyDefinition());
            var settings = DispatchProxy.Create<ISettingModel, CallbackProxy>();
            ((CallbackProxy)settings).Callback = (method, _) =>
                method.Name == nameof(ISettingModel.GetContext) ? new MainWindowSettingContext() : null;
            var registry = DispatchProxy.Create<IEditorCommandRegistry, CallbackProxy>();
            var edits = 0;
            Component selected = null;
            ((CallbackProxy)registry).Callback = (method, args) =>
            {
                if (method.Name != nameof(IEditorCommandRegistry.Execute)) return null;
                var change = (ChangePropertyCommandData)args[1];
                if (!Equals(change.Property.Value, change.Value))
                {
                    edits++;
                    change.Property.Value = change.Value;
                    hooks.Shoot(new PropertyChangedHook { Component = change.Component ?? selected, Property = change.Property });
                }
                return true;
            };
            var resources = new TestResources(hooks, null, (IUINotifyModel)Create("UINotifyModel"),
                registry, settings, properties: properties);
            var old = ViewModelBase.ResourceModel;
            typeof(ViewModelBase).GetProperty(nameof(ViewModelBase.ResourceModel)).SetValue(null, resources);
            var dto = Activator.CreateInstance(assembly.GetType("TypeD.Models.DTO.ProjectDTO", true));
            var project = (Project)Activator.CreateInstance(typeof(Project),
                BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { Path.GetTempPath(), dto }, null);
            var source = new Component { ClassName = "Animation" };
            var first = new Component { ClassName = "First" };
            var second = new Component { ClassName = "Second" };
            typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(first, source);
            typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(second, source);
            var firstValue = new Property { Name = "Amount", Type = typeof(int), Value = 10 };
            var secondValue = new Property { Name = "Amount", Type = typeof(int), Value = 20 };
            first.Properties.Add(firstValue);
            second.Properties.Add(secondValue);
            selected = first;
            Window window = null;
            try
            {
                var panel = new PropertiesPanel(project);
                var model = (PropertiesViewModel)panel.DataContext;
                window = new Window { Content = panel, Width = 400, Height = 400 };
                window.Show();
                void Focus(Component component)
                {
                    selected = component;
                    hooks.Shoot(new ComponentFocusHook { Project = project, Component = component });
                }
                void Request(Guid id, bool active = true) => hooks.Shoot(new PropertyPreviewHook
                    { Project = project, Source = source, RequestId = id, Active = active });
                void Respond(Guid id, int firstAmount, int secondAmount) => hooks.Shoot(new PropertyPreviewHook
                {
                    Project = project, Source = source, RequestId = id, Active = true,
                    Values = new Dictionary<Component, IReadOnlyDictionary<string, object>>
                    {
                        [first] = new Dictionary<string, object> { ["Amount"] = firstAmount },
                        [second] = new Dictionary<string, object> { ["Amount"] = secondAmount }
                    }
                });
                Focus(first);
                var oldFrame = Guid.NewGuid();
                var newFrame = Guid.NewGuid();
                Request(oldFrame);
                Request(newFrame);
                Respond(oldFrame, 11, 21);
                Assert.Equal(10, Assert.Single(model.PropertyNodes).Value);
                Respond(newFrame, 15, 25);
                Assert.Equal(15, Assert.Single(model.PropertyNodes).Value);
                var editorSession = new PropertyEditorSession(first, firstValue, Assert.Single(model.PropertyNodes), null);
                Assert.Equal(15, editorSession.Value);
                Update(window);
                Assert.Contains(panel.GetVisualDescendants().OfType<TextBox>(), text => text.Text == "15");
                Assert.Equal(10, firstValue.Value);
                Assert.Equal(0, edits);
                Focus(second);
                Assert.Equal(25, Assert.Single(model.PropertyNodes).Value);
                Assert.Equal(20, secondValue.Value);
                Focus(first);
                Assert.Equal(15, Assert.Single(model.PropertyNodes).Value);
                Assert.Single(model.PropertyNodes).Value = 12;
                Assert.Equal(12, firstValue.Value);
                Assert.Equal(12, Assert.Single(model.PropertyNodes).Value);
                Assert.Equal(1, edits);
                Respond(newFrame, 15, 25);
                Assert.Equal(12, Assert.Single(model.PropertyNodes).Value);
                var lastFrame = Guid.NewGuid();
                Request(lastFrame);
                Respond(lastFrame, 18, 28);
                Assert.Single(model.PropertyNodes).Value = 12;
                Assert.Equal(12, Assert.Single(model.PropertyNodes).Value);
                Assert.Equal(1, edits);
                Respond(lastFrame, 18, 28);
                Assert.Equal(12, Assert.Single(model.PropertyNodes).Value);
                lastFrame = Guid.NewGuid();
                Request(lastFrame);
                Respond(lastFrame, 18, 28);
                Request(Guid.NewGuid(), active: false);
                Assert.Equal(12, Assert.Single(model.PropertyNodes).Value);
                Respond(lastFrame, 18, 28);
                Assert.Equal(12, Assert.Single(model.PropertyNodes).Value);
            }
            finally
            {
                window?.Close();
                typeof(ViewModelBase).GetProperty(nameof(ViewModelBase.ResourceModel)).SetValue(null, old);
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task BrowserDefinitionsDropAsChildrenThroughTheAddCommand()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(DockAutoHideTests.TestAppBuilder));
        await session.Dispatch(() =>
        {
            var assembly = typeof(TypeDInit).Assembly;
            var hooks = (IHookModel)Activator.CreateInstance(assembly.GetType("TypeD.Models.HookModel", true));
            var registry = (IEditorCommandRegistry)Activator.CreateInstance(assembly.GetType("TypeD.Models.EditorCommandRegistry", true));
            var dto = Activator.CreateInstance(assembly.GetType("TypeD.Models.DTO.ProjectDTO", true));
            var project = (Project)Activator.CreateInstance(typeof(Project),
                BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { Path.GetTempPath(), dto }, null);
            var root = new Component { ClassName = "Root" };
            var target = new Component { ClassName = "Target" };
            root.Children.Add(target);
            typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(target, root);
            var selection = DispatchProxy.Create<INodeSelectionModel, CallbackProxy>();
            ((CallbackProxy)selection).Callback = (method, _) => method.Name switch
            {
                "get_Project" => project, "get_OpenedComponent" => root,
                "get_SelectedNodes" => Array.Empty<Component>(), _ => null
            };
            var logs = new List<string>();
            var logger = DispatchProxy.Create<ILogModel, CallbackProxy>();
            ((CallbackProxy)logger).Callback = (_, args) => { logs.Add((string)args[0]); return null; };
            var settings = DispatchProxy.Create<ISettingModel, CallbackProxy>();
            ((CallbackProxy)settings).Callback = (_, _) => null;
            var notifications = (IUINotifyModel)Activator.CreateInstance(assembly.GetType("TypeD.Models.UINotifyModel", true));
            var resources = new TestResources(hooks, selection, notifications, registry, settings, logger);
            registry.Init(resources);
            var requests = new List<AddNodeCommandData>();
            var allowed = true;
            using var registration = registry.Register("node.add-child", "Add child", "", "global", null,
                parameter => requests.Add(Assert.IsType<AddNodeCommandData>(parameter)),
                parameter => allowed && parameter is AddNodeCommandData request && ReferenceEquals(request.Node, target));
            var resourceProperty = typeof(ViewModelBase).GetProperty(nameof(ViewModelBase.ResourceModel));
            var previousResources = ViewModelBase.ResourceModel;
            resourceProperty.SetValue(null, resources);
            Window window = null;
            try
            {
                var panel = new ComponentExplorerPanel(project);
                window = new Window { Width = 500, Height = 500, Content = panel };
                window.Show();
                hooks.Shoot(new ComponentFocusHook { Project = project, Component = root, Root = true });
                Update(window);
                var model = Assert.IsType<ComponentExplorerViewModel>(panel.DataContext);
                var targetNode = Assert.Single(Assert.Single(model.Nodes).Nodes);
                var row = panel.GetVisualDescendants().OfType<Border>()
                    .Single(border => border.Classes.Contains("noderow") && ReferenceEquals(border.DataContext, targetNode));
                var definition = new Component { ClassName = "Dragged" };
                ViewerDragPayload.SetComponent(definition);
                DragEventArgs Drag(Avalonia.Interactivity.RoutedEvent<DragEventArgs> routedEvent)
                {
                    var data = new DataTransfer();
                    data.Add(DataTransferItem.CreateText(definition.FullName));
                    var drag = new DragEventArgs(routedEvent, data, row, new Point(10, 1), KeyModifiers.None);
                    row.RaiseEvent(drag);
                    return drag;
                }
                Assert.Equal(DragDropEffects.Copy, Drag(DragDrop.DragOverEvent).DragEffects);
                Assert.True(targetNode.IsDropChild);
                Assert.False(targetNode.IsDropBefore);
                Assert.Equal(DragDropEffects.Copy, Drag(DragDrop.DropEvent).DragEffects);
                var request = Assert.Single(requests);
                Assert.Same(project, request.Project);
                Assert.Same(target, request.Node);
                Assert.Same(definition, request.Definition);
                Assert.False(targetNode.IsDropChild);
                allowed = false;
                Assert.Equal(DragDropEffects.None, Drag(DragDrop.DragOverEvent).DragEffects);
                Assert.Equal(DragDropEffects.None, Drag(DragDrop.DropEvent).DragEffects);
                Assert.Single(requests);
                Assert.Single(logs);
                allowed = true;
                Drag(DragDrop.DragOverEvent);
                Assert.True(targetNode.IsDropChild);
                Drag(DragDrop.DragLeaveEvent);
                Assert.False(targetNode.IsDropChild);
            }
            finally
            {
                ViewerDragPayload.Clear();
                window?.Close();
                resourceProperty.SetValue(null, previousResources);
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task RebuildingTreePreservesStateAndRefreshesSelectedComponent()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(DockAutoHideTests.TestAppBuilder));
        await session.Dispatch(() =>
        {
            var assembly = typeof(TypeDInit).Assembly;
            object Create(string name) => Activator.CreateInstance(assembly.GetType("TypeD.Models." + name, true));
            var hooks = (IHookModel)Create("HookModel");
            var selection = (INodeSelectionModel)Create("NodeSelectionModel");
            var resources = new TestResources(hooks, selection, (IUINotifyModel)Create("UINotifyModel"));
            var resourceProperty = typeof(ViewModelBase).GetProperty(nameof(ViewModelBase.ResourceModel));
            var previousResources = ViewModelBase.ResourceModel;
            resourceProperty.SetValue(null, resources);
            var dto = Activator.CreateInstance(assembly.GetType("TypeD.Models.DTO.ProjectDTO", true));
            var project = (Project)Activator.CreateInstance(typeof(Project),
                BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { Path.GetTempPath(), dto }, null);

            var first = new Component { ClassName = "Beta", Namespace = "Game.Group.Inner" };
            Populate(project, first, reverse: false);
            var panel = new ComponentBrowserPanel(project);
            var tree = panel.FindControl<TreeView>("TreeView");
            var window = new Window { Width = 400, Height = 400, Content = panel };
            window.Show();
            try
            {
                Update(window);
                var group = Assert.IsType<ComponentBrowserViewModel.Node>(tree.Items[0]);
                var groupItem = Assert.IsType<TreeViewItem>(tree.ContainerFromItem(group));
                groupItem.IsExpanded = true;
                Update(window);
                var inner = Assert.Single(group.Nodes);
                var innerItem = Assert.IsType<TreeViewItem>(groupItem.ContainerFromItem(inner));
                innerItem.IsExpanded = true;
                Update(window);
                var selected = inner.Nodes.Single(node => node.Key.EndsWith("Beta"));
                tree.SelectedItem = selected;
                Assert.Same(first, selection.SelectedComponentType);

                var replacement = new Component { ClassName = "Beta", Namespace = "Game.Group.Inner" };
                project.ComponentTree.Clear();
                Populate(project, replacement, reverse: true);
                var sourceInner = project.ComponentTree.Get("Group").Get("Group.Inner");
                sourceInner.Get("Game.Group.Inner.Beta").Name = "*Beta";
                sourceInner.AddNode("Aardvark", "Game.Group.Inner.Aardvark",
                    new Component { ClassName = "Aardvark", Namespace = "Game.Group.Inner" });
                sourceInner.Nodes.Remove(sourceInner.Get("Game.Group.Inner.Alpha"));
                hooks.Shoot(new ComponentTreeBuiltHook(project.ComponentTree));
                Update(window);

                Assert.Same(group, tree.Items[0]);
                Assert.Same(inner, Assert.Single(group.Nodes));
                Assert.True(groupItem.IsExpanded);
                Assert.True(innerItem.IsExpanded);
                Assert.Same(selected, tree.SelectedItem);
                Assert.Same(replacement, selected.Context.Item);
                Assert.Same(replacement, selection.SelectedComponentType);
                Assert.Equal(new[] { "Aardvark", "*Beta", "Gamma" }, inner.Nodes.Select(node => node.Name));
                Assert.Contains(tree.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "*Beta");

                sourceInner.Nodes.Remove(sourceInner.Get("Game.Group.Inner.Beta"));
                hooks.Shoot(new ComponentTreeBuiltHook(project.ComponentTree));
                Update(window);
                Assert.Null(tree.SelectedItem);
                Assert.Null(selection.SelectedComponentType);

                tree.SelectedItem = inner.Nodes.Single(node => node.Name == "Gamma");

                selection.SetComponentExplorerActive();
                project.ComponentTree.Clear();
                Populate(project, replacement, reverse: false);
                hooks.Shoot(new ComponentTreeBuiltHook(project.ComponentTree));
                Update(window);
                Assert.True(selection.IsComponentExplorerActive);
                Assert.Equal("Gamma", ((ComponentBrowserViewModel.Node)tree.SelectedItem).Name);

                project.ComponentTree.Clear();
                hooks.Shoot(new ComponentTreeBuiltHook(project.ComponentTree));
                Update(window);
                Assert.Null(tree.SelectedItem);
                Assert.Empty(tree.Items);
                Assert.True(selection.IsComponentExplorerActive);
            }
            finally
            {
                window.Close();
                resourceProperty.SetValue(null, previousResources);
            }
        }, CancellationToken.None);
    }

    private static void Populate(Project project, Component selected, bool reverse)
    {
        var tree = project.ComponentTree;
        tree.AddNode("Group", "Group", "namespace");
        var group = tree.Get("Group");
        group.AddNode("Inner", "Group.Inner", "namespace");
        var inner = group.Get("Group.Inner");
        var names = reverse ? new[] { "Gamma", "Beta", "Alpha" } : new[] { "Beta", "Alpha", "Gamma" };
        foreach (var name in names)
            inner.AddNode(name, "Game.Group.Inner." + name,
                name == "Beta" ? selected : new Component { ClassName = name, Namespace = "Game.Group.Inner" });
    }

    private static void Update(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    public class CallbackProxy : DispatchProxy
    {
        public Func<MethodInfo, object[], object> Callback { get; set; }
        protected override object Invoke(MethodInfo method, object[] args) => Callback(method, args);
    }

    private sealed class TestResources(IHookModel hooks, INodeSelectionModel selection, IUINotifyModel notifications,
        IEditorCommandRegistry commands = null, ISettingModel settings = null, ILogModel logger = null,
        IPropertyModel properties = null) : IResourceModel
    {
        public void Init(IResourceModel resources) { }
        public T Get<T>() where T : class =>
            typeof(T) == typeof(IHookModel) ? (T)hooks :
            typeof(T) == typeof(INodeSelectionModel) ? (T)selection :
            typeof(T) == typeof(IEditorCommandRegistry) ? (T)commands :
            typeof(T) == typeof(ISettingModel) ? (T)settings :
            typeof(T) == typeof(IPropertyModel) ? (T)properties :
            typeof(T) == typeof(ILogModel) ? (T)logger :
            typeof(T) == typeof(IUINotifyModel) ? (T)notifications : null;
        public T Get<T>(string key) where T : class => throw new NotImplementedException();
        public void Add(List<object> values) => throw new NotImplementedException();
        public void Add(object value) => throw new NotImplementedException();
        public void Add(string key, object value) => throw new NotImplementedException();
        public void Add(List<Tuple<string, object>> values) => throw new NotImplementedException();
        public void Remove(string key) => throw new NotImplementedException();
    }
}
