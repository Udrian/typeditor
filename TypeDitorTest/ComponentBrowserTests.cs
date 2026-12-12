using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TypeD;
using TypeD.Models.Data;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Interfaces;
using TypeD.ViewModel;
using TypeDitor.View.Panels;
using TypeDitor.ViewModel.Panels;

namespace TypeDitorTest;

public class ComponentBrowserTests
{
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

    private sealed class TestResources(IHookModel hooks, INodeSelectionModel selection, IUINotifyModel notifications) : IResourceModel
    {
        public void Init(IResourceModel resources) { }
        public T Get<T>() where T : class =>
            typeof(T) == typeof(IHookModel) ? (T)hooks :
            typeof(T) == typeof(INodeSelectionModel) ? (T)selection :
            typeof(T) == typeof(IUINotifyModel) ? (T)notifications : null;
        public T Get<T>(string key) where T : class => throw new NotImplementedException();
        public void Add(List<object> values) => throw new NotImplementedException();
        public void Add(object value) => throw new NotImplementedException();
        public void Add(string key, object value) => throw new NotImplementedException();
        public void Add(List<Tuple<string, object>> values) => throw new NotImplementedException();
        public void Remove(string key) => throw new NotImplementedException();
    }
}
