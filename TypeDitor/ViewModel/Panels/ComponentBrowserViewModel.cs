using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using TypeD.Models;
using TypeD.Helpers;
using TypeD.Models.Data;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Interfaces;
using TypeD.ViewModel;

namespace TypeDitor.ViewModel.Panels
{
    internal class ComponentBrowserViewModel : ViewModelBase
    {
        public class Node : ObservableObject
        {
            public TypeD.Models.Data.Project Project { get; set; }
            private bool isExpanded;
            public bool IsExpanded
            {
                get => isExpanded;
                set => SetProperty(ref isExpanded, value);
            }
            private ToolTip toolTip;
            public ToolTip ToolTip => Context.Item is Component ? toolTip ??= new ToolTip() : null;
            public Bitmap Icon
            {
                get
                {
                    if (Context.Item is Component component)
                        return IconCache.Get(Project, component.ResolvedIcon);
                    return NamespaceIcon.Value;
                }
            }

            private static readonly Lazy<Bitmap> NamespaceIcon = new Lazy<Bitmap>(() =>
            {
                try
                {
                    return new Bitmap(AssetLoader.Open(new Uri("avares://TypeDitor/Icons/namespace.png")));
                }
                catch (Exception)
                {
                    return null;
                }
            });
            public string Name { get { return Context.Name; } }
            public string Key { get { return Context.Key; } }
            public string Component { 
                get {
                    var component = Context.Item as Component;
                    return component == null ? Context.Item.ToString() : component.RootBaseComponent.ClassName; 
                } 
            }
            public TypeD.View.TreeNodes.Node Context { get; set; }
            public ObservableCollection<Node> Nodes { get; set; }

            public void UpdateContext(TypeD.View.TreeNodes.Node context)
            {
                Context = context;
                OnPropertyChanged(nameof(Name));
                OnPropertyChanged(nameof(Icon));
                OnPropertyChanged(nameof(Component));
                OnPropertyChanged(nameof(ToolTip));
            }
        }

        // Models
        IHookModel HookModel { get; set; }
        IEditorCommandRegistry EditorCommandRegistry { get; set; }
        INodeSelectionModel NodeSelectionModel { get; set; }

        // View
        TreeView TreeView { get; set; }

        // Data
        public Project LoadedProject { get; private set; }
        ObservableCollection<Node> Nodes { get; set; }
        private bool updatingTree;

        // Commands

        // Constructors
        public ComponentBrowserViewModel(Control element, Project loadedProject, TreeView treeView) : base(element)
        {
            HookModel = ResourceModel.Get<IHookModel>();
            EditorCommandRegistry = ResourceModel.Get<IEditorCommandRegistry>();
            NodeSelectionModel = ResourceModel.Get<INodeSelectionModel>();
            LoadedProject = loadedProject;
            TreeView = treeView;

            HookModel.AddHook<ComponentTreeBuiltHook>(BuildTree);
            Nodes = new ObservableCollection<Node>();
            SyncTree(LoadedProject.ComponentTree.Nodes, Nodes);
            TreeView.ItemsSource = Nodes;

        }

        // Functions
        private void SyncTree(IList<TypeD.View.TreeNodes.Node> treeNodes, ObservableCollection<Node> nodes)
        {
            var ordered = treeNodes
                .OrderBy(node => node.Key, StringComparer.OrdinalIgnoreCase)
                .ThenBy(node => node.Key, StringComparer.Ordinal)
                .ThenBy(node => node.Item is Component ? 1 : 0)
                .ToList();

            for (var i = nodes.Count - 1; i >= 0; i--)
            {
                if (!ordered.Any(node => SameNode(nodes[i], node)))
                    nodes.RemoveAt(i);
            }

            for (var i = 0; i < ordered.Count; i++)
            {
                var treeNode = ordered[i];
                var existingIndex = -1;
                for (var j = i; j < nodes.Count; j++)
                {
                    if (SameNode(nodes[j], treeNode))
                    {
                        existingIndex = j;
                        break;
                    }
                }

                if (existingIndex < 0)
                {
                    nodes.Insert(i, new Node
                    {
                        Project = LoadedProject,
                        Context = treeNode,
                        Nodes = new ObservableCollection<Node>()
                    });
                }
                else
                {
                    if (existingIndex != i)
                        nodes.Move(existingIndex, i);
                    nodes[i].UpdateContext(treeNode);
                }

                SyncTree(treeNode.Nodes, nodes[i].Nodes);
            }
        }

        private static bool SameNode(Node node, TypeD.View.TreeNodes.Node treeNode) =>
            node.Key == treeNode.Key && (node.Context.Item is Component) == (treeNode.Item is Component);

        private static bool ContainsNode(IEnumerable<Node> nodes, Node selected) =>
            nodes.Any(node => ReferenceEquals(node, selected) || ContainsNode(node.Nodes, selected));

        public void DoubleClickItem(Node node)
        {
            var component = node.Context.Item as Component;
            if (component == null) return;
            EditorCommandRegistry.Execute("component.open", new OpenComponentCommandData() { Project = LoadedProject, Component = component });
        }

        public void ContextMenuOpened(ContextMenu contextMenu, Node node)
        {
            NodeSelectionModel.SetComponentBrowserActive(LoadedProject, node?.Context.Item as Component);

            var componentTypeBrowserContextMenuOpenedHook = new ComponentTypeBrowserContextMenuOpenedHook(node?.Context);
            HookModel.Shoot(componentTypeBrowserContextMenuOpenedHook);

            contextMenu.Items.Clear();
            ViewHelper.InitContextMenu(contextMenu, componentTypeBrowserContextMenuOpenedHook.Menu, this);
        }

        public void SelectionChanged(Node node)
        {
            if (!updatingTree)
                NodeSelectionModel.SetComponentBrowserActive(LoadedProject, node?.Context.Item as Component);
        }

        public void BrowserFocused()
        {
            NodeSelectionModel.SetComponentBrowserActive(
                LoadedProject,
                (TreeView.SelectedItem as Node)?.Context.Item as Component);
        }

        public bool TryExecuteShortcut(string shortcut)
        {
            return EditorCommandRegistry.TryExecuteShortcut(shortcut, "global");
        }

        private void BuildTree(ComponentTreeBuiltHook hook)
        {
            if (hook.Tree != LoadedProject.ComponentTree)
                return;

            Dispatcher.UIThread.Invoke(() =>
            {
                var browserActive = NodeSelectionModel.IsComponentBrowserActive
                    && ReferenceEquals(NodeSelectionModel.Project, LoadedProject);
                updatingTree = true;
                try
                {
                    SyncTree(LoadedProject.ComponentTree.Nodes, Nodes);
                    if (TreeView.SelectedItem is Node selected && !ContainsNode(Nodes, selected))
                        TreeView.SelectedItem = null;
                }
                finally
                {
                    updatingTree = false;
                }

                if (browserActive)
                    SelectionChanged(TreeView.SelectedItem as Node);
            });
        }
    }
}
