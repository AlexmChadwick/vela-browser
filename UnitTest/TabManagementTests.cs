using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Orion
{
    [Collection("MainWindowViewModel shared state")]
    public class TabManagementTests : IDisposable
    {
        private static Profile TestProfile => new() { Id = 1, Name = "Test", IsDefault = true };

        public TabManagementTests()
        {
            MainWindowViewModel.ResetSharedState();
            OrionBackend.ResetStubState();
        }

        public void Dispose()
        {
            MainWindowViewModel.ResetSharedState();
            OrionBackend.ResetStubState();
        }

        private static List<BrowserTab> Flat(MainWindowViewModel vm) => [.. vm.ActiveGroup!.Model.FlattenedTabs];

        // ---- Mute ----

        [Fact]
        public void AudioIndicator_ShowsWhenPlayingOrMuted()
        {
            var tab = new BrowserTab();
            Assert.False(tab.ShowsAudioIndicator);

            tab.IsPlayingAudio = true;
            Assert.True(tab.ShowsAudioIndicator);
            Assert.Equal("", tab.AudioIndicatorGlyph);
            Assert.Equal("Mute tab", tab.AudioIndicatorToolTip);

            tab.IsMuted = true;
            Assert.Equal("", tab.AudioIndicatorGlyph);
            Assert.Equal("Unmute tab", tab.AudioIndicatorToolTip);

            // A muted tab keeps its indicator after the page falls silent.
            tab.IsPlayingAudio = false;
            Assert.True(tab.ShowsAudioIndicator);
        }

        [Fact]
        public void SetTabMuted_UpdatesTabAndLiveView()
        {
            var vm = new MainWindowViewModel(TestProfile);
            BrowserTab tab = vm.ActiveTab!;
            var view = new NativeWebView();
            vm.GetOrCreateTabViewModel(tab).NativeWebView = view;

            vm.SetTabMuted(tab, true);

            Assert.True(tab.IsMuted);
            Assert.True(view.LastAudioMuted);

            vm.ToggleTabMuted(tab);
            Assert.False(tab.IsMuted);
            Assert.False(view.LastAudioMuted);
        }

        [Fact]
        public void SetTabMuted_WithoutView_OnlyRecordsOnTab()
        {
            var vm = new MainWindowViewModel(TestProfile);
            BrowserTab tab = vm.ActiveTab!;

            vm.SetTabMuted(tab, true);

            Assert.True(tab.IsMuted);
        }

        [Fact]
        public void OtherTabsMuting_SkipsKeptTabAndToggles()
        {
            var vm = new MainWindowViewModel(TestProfile);
            BrowserTab first = vm.ActiveTab!;
            BrowserTab second = vm.CreateNewTab("https://a.com")!;
            BrowserTab third = vm.CreateNewTab("https://b.com")!;

            Assert.False(vm.AreOtherTabsMuted(second));
            vm.SetOtherTabsMuted(second, true);

            Assert.True(first.IsMuted);
            Assert.False(second.IsMuted);
            Assert.True(third.IsMuted);
            Assert.True(vm.AreOtherTabsMuted(second));

            vm.SetOtherTabsMuted(second, false);
            Assert.False(first.IsMuted);
            Assert.False(third.IsMuted);
        }

        [Fact]
        public void AreOtherTabsMuted_FalseWithNoOtherTabs()
        {
            var vm = new MainWindowViewModel(TestProfile);
            Assert.False(vm.AreOtherTabsMuted(vm.ActiveTab!));
        }

        // ---- Duplicate ----

        [Fact]
        public void DuplicateTab_InsertsRightAfterOriginalAndActivates()
        {
            var vm = new MainWindowViewModel(TestProfile);
            BrowserTab a = vm.CreateNewTab("https://a.com", "A")!;
            _ = vm.CreateNewTab("https://b.com", "B");
            a.IsMuted = true;

            BrowserTab? dup = vm.DuplicateTab(a);

            Assert.NotNull(dup);
            List<BrowserTab> flat = Flat(vm);
            Assert.Equal(flat.IndexOf(a) + 1, flat.IndexOf(dup));
            Assert.Equal(dup, vm.ActiveTab);
            Assert.Equal("https://a.com", dup.Url);
            Assert.Equal("A", dup.Title);
            Assert.True(dup.IsMuted);
            Assert.NotEqual(a.Id, dup.Id);
        }

        [Fact]
        public void DuplicateTab_OfPinnedTab_IsUnpinnedAfterPinnedSection()
        {
            var vm = new MainWindowViewModel(TestProfile);
            BrowserTab pinned = vm.CreateNewTab("https://p.com")!;
            pinned.IsPinned = true;
            vm.ActiveGroup!.Model.EnforcePinnedConstraints();

            BrowserTab? dup = vm.DuplicateTab(pinned);

            Assert.NotNull(dup);
            Assert.False(dup.IsPinned);
            List<BrowserTab> flat = Flat(vm);
            Assert.True(flat.IndexOf(dup) > flat.IndexOf(pinned));
        }

        // ---- Close variants ----

        [Fact]
        public void CloseTabsToTheLeft_ClosesOnlyEarlierTabs()
        {
            var vm = new MainWindowViewModel(TestProfile);
            BrowserTab a = vm.CreateNewTab("https://a.com")!;
            BrowserTab b = vm.CreateNewTab("https://b.com")!;
            BrowserTab c = vm.CreateNewTab("https://c.com")!;
            long groupId = vm.ActiveGroup!.Model.Id;

            int closed = vm.CloseTabsToTheLeft(b);

            Assert.Equal(2, closed);
            Assert.Equal(new List<BrowserTab> { b, c }, Flat(vm));
            Assert.Equal(c, vm.ActiveTab);
            Assert.DoesNotContain(OrionBackend.GetTabs(groupId), t => t.Id == a.Id);
        }

        [Fact]
        public void CloseTabsToTheLeft_ActiveClosedMovesToKeptTab()
        {
            var vm = new MainWindowViewModel(TestProfile);
            BrowserTab a = vm.CreateNewTab("https://a.com")!;
            BrowserTab b = vm.CreateNewTab("https://b.com")!;
            vm.SwitchToTab(a);

            _ = vm.CloseTabsToTheLeft(b);

            Assert.Equal(b, vm.ActiveTab);
        }

        [Fact]
        public void CloseTabsToTheLeft_FirstTab_ClosesNothing()
        {
            var vm = new MainWindowViewModel(TestProfile);
            _ = vm.CreateNewTab("https://a.com");
            BrowserTab first = Flat(vm)[0];

            Assert.Equal(0, vm.CloseTabsToTheLeft(first));
            Assert.Equal(2, Flat(vm).Count);
        }

        [Fact]
        public void CloseTabsToTheLeft_KeepsPinnedTabs()
        {
            var vm = new MainWindowViewModel(TestProfile);
            BrowserTab pinned = vm.CreateNewTab("https://p.com")!;
            pinned.IsPinned = true;
            vm.ActiveGroup!.Model.EnforcePinnedConstraints();
            BrowserTab b = vm.CreateNewTab("https://b.com")!;

            _ = vm.CloseTabsToTheLeft(b);

            Assert.Contains(pinned, Flat(vm));
        }

        private static (BrowserTab Parent, BrowserTab Child, BrowserTab Grandchild) AddTree(MainWindowViewModel vm)
        {
            TabGroup group = vm.ActiveGroup!.Model;
            BrowserTab parent = vm.CreateNewTab("https://parent.com")!;
            BrowserTab child = vm.CreateNewTab("https://child.com")!;
            BrowserTab grandchild = vm.CreateNewTab("https://grandchild.com")!;
            _ = group.Tabs.Remove(child);
            _ = group.Tabs.Remove(grandchild);
            parent.Children.Add(child);
            child.Children.Add(grandchild);
            group.NotifyTreeChanged();
            return (parent, child, grandchild);
        }

        [Fact]
        public void CloseTabTree_ClosesTabAndAllDescendants()
        {
            var vm = new MainWindowViewModel(TestProfile);
            BrowserTab root = Flat(vm)[0];
            (BrowserTab parent, BrowserTab child, BrowserTab grandchild) = AddTree(vm);
            BrowserTab other = vm.CreateNewTab("https://other.com")!;
            long groupId = vm.ActiveGroup!.Model.Id;

            bool closeWindow = vm.CloseTabTree(parent);

            Assert.False(closeWindow);
            Assert.Equal(new List<BrowserTab> { root, other }, Flat(vm));
            List<long> remainingIds = [.. OrionBackend.GetTabs(groupId).Select(t => t.Id)];
            Assert.DoesNotContain(parent.Id, remainingIds);
            Assert.DoesNotContain(child.Id, remainingIds);
            Assert.DoesNotContain(grandchild.Id, remainingIds);
        }

        [Fact]
        public void CloseTabTree_ActiveInsideTree_ActivatesTabAfterIt()
        {
            var vm = new MainWindowViewModel(TestProfile);
            (BrowserTab parent, BrowserTab child, _) = AddTree(vm);
            BrowserTab other = vm.CreateNewTab("https://other.com")!;
            BrowserTab bystander = vm.CreateNewTab("https://bystander.com")!;
            vm.SwitchToTab(other);
            vm.SwitchToTab(child);

            // The last-active tab is "other" and survives; with the setting
            // off the tab after the tree must win instead.
            OrionBackend.BoolSettingOverrides.Value = new()
            {
                ["settings::tabs::return_to_last_active_tab_when_closing_current_tab"] = false,
            };
            _ = vm.CloseTabTree(parent);

            Assert.Equal(other, vm.ActiveTab);
            Assert.Contains(bystander, Flat(vm));
        }

        [Fact]
        public void CloseTabTree_WholeGroup_ReportsWindowShouldClose()
        {
            var vm = new MainWindowViewModel(TestProfile);
            BrowserTab only = vm.ActiveTab!;

            Assert.True(vm.CloseTabTree(only));
        }

        [Fact]
        public void CloseTabTree_PinnedTabIsProtected()
        {
            var vm = new MainWindowViewModel(TestProfile);
            BrowserTab pinned = vm.CreateNewTab("https://p.com")!;
            pinned.IsPinned = true;

            Assert.False(vm.CloseTabTree(pinned));
            Assert.Contains(pinned, Flat(vm));
        }

        // ---- Suspend ----

        [Fact]
        public void SuspendTab_DisposesViewKeepsTabDataAndMarksHibernated()
        {
            var vm = new MainWindowViewModel(TestProfile);
            BrowserTab background = vm.CreateNewTab("https://bg.com", "Background")!;
            BrowserTab active = vm.CreateNewTab("https://fg.com")!;
            background.IsMuted = true;
            background.IsPlayingAudio = true;
            var view = new NativeWebView();
            BrowserTabViewModel tabVm = vm.GetOrCreateTabViewModel(background);
            tabVm.NativeWebView = view;
            bool detached = false;

            bool suspended = vm.SuspendTab(background, _ => detached = true);

            Assert.True(suspended);
            Assert.True(detached);
            Assert.True(view.IsDisposed);
            Assert.Null(tabVm.NativeWebView);
            Assert.True(background.IsHibernated);
            Assert.False(background.IsPlayingAudio);
            Assert.True(background.IsMuted);
            Assert.Equal("https://bg.com", background.Url);
            Assert.Equal("Background", background.Title);
            Assert.Equal(active, vm.ActiveTab);
        }

        [Fact]
        public void SuspendTab_RefusesActiveTabAndTabsWithoutView()
        {
            var vm = new MainWindowViewModel(TestProfile);
            BrowserTab background = vm.CreateNewTab("https://bg.com")!;
            BrowserTab active = vm.CreateNewTab("https://fg.com")!;
            vm.GetOrCreateTabViewModel(active).NativeWebView = new NativeWebView();

            Assert.False(vm.CanSuspendTab(active));
            Assert.False(vm.SuspendTab(active));
            Assert.False(vm.CanSuspendTab(background));
            Assert.False(active.IsHibernated);
        }

        [Fact]
        public void SuspendOtherTabs_SuspendsEveryOtherLoadedTab()
        {
            var vm = new MainWindowViewModel(TestProfile);
            BrowserTab a = vm.CreateNewTab("https://a.com")!;
            BrowserTab b = vm.CreateNewTab("https://b.com")!;
            BrowserTab keep = vm.CreateNewTab("https://keep.com")!;
            vm.GetOrCreateTabViewModel(a).NativeWebView = new NativeWebView();
            vm.GetOrCreateTabViewModel(b).NativeWebView = new NativeWebView();
            vm.GetOrCreateTabViewModel(keep).NativeWebView = new NativeWebView();

            int count = vm.SuspendOtherTabs(keep);

            Assert.Equal(2, count);
            Assert.True(a.IsHibernated);
            Assert.True(b.IsHibernated);
            Assert.False(keep.IsHibernated);
            Assert.NotNull(vm.FindTabViewModel(keep)!.NativeWebView);
        }

        // ---- Moving between windows ----

        [Fact]
        public void MoveTabToNewWindowGroup_RemovesTabTreeKeepsItInDatabase()
        {
            var vm = new MainWindowViewModel(TestProfile);
            BrowserTab root = Flat(vm)[0];
            (BrowserTab parent, BrowserTab child, _) = AddTree(vm);
            child.IsMuted = true;

            OrionBackend.PersistedTabGroup? moved = vm.MoveTabToNewWindowGroup(parent, out HashSet<long> muted);

            Assert.NotNull(moved);
            Assert.True(moved.IsTabGroup);
            Assert.Equal(parent.Id, moved.SelectedTabId);
            Assert.Equal(new List<BrowserTab> { root }, Flat(vm));
            Assert.Equal(new List<long> { child.Id }, muted.ToList());
        }

        [Fact]
        public void CanMoveTabToNewWindow_FalseForOnlyTabAndPinnedTabs()
        {
            var vm = new MainWindowViewModel(TestProfile);
            BrowserTab only = vm.ActiveTab!;
            Assert.False(vm.CanMoveTabToNewWindow(only));
            Assert.Null(vm.MoveTabToNewWindowGroup(only, out _));

            BrowserTab pinned = vm.CreateNewTab("https://p.com")!;
            pinned.IsPinned = true;
            Assert.False(vm.CanMoveTabToNewWindow(pinned));

            BrowserTab normal = vm.CreateNewTab("https://n.com")!;
            Assert.True(vm.CanMoveTabToNewWindow(normal));
        }

        [Fact]
        public void AdoptTabsFrom_MovesUnpinnedTabsWithTreesAndMuteState()
        {
            var target = new MainWindowViewModel(TestProfile);
            BrowserTab targetTab = target.ActiveTab!;
            var source = new MainWindowViewModel(TestProfile);
            _ = source.CreateNewTab("https://extra.com");
            (BrowserTab parent, BrowserTab child, _) = AddTree(source);
            parent.IsMuted = true;
            int sourceTabCount = Flat(source).Count;

            int moved = target.AdoptTabsFrom(source);

            Assert.Equal(sourceTabCount, moved);
            List<BrowserTab> flat = Flat(target);
            Assert.Equal(1 + sourceTabCount, flat.Count);
            Assert.Equal(targetTab, flat[0]);

            BrowserTab adoptedParent = flat.First(t => t.Id == parent.Id);
            Assert.True(adoptedParent.IsMuted);
            Assert.True(adoptedParent.IsHibernated);
            Assert.Equal(target.ActiveGroup!.Model.Id, adoptedParent.GroupId);
            Assert.Equal(child.Id, Assert.Single(adoptedParent.Children).Id);
            Assert.NotSame(parent, adoptedParent);
        }

        [Fact]
        public void AdoptTabsFrom_Self_DoesNothing()
        {
            var vm = new MainWindowViewModel(TestProfile);
            Assert.Equal(0, vm.AdoptTabsFrom(vm));
        }

        [Fact]
        public void MuteTabsById_MutesMatchingTabsOnly()
        {
            var vm = new MainWindowViewModel(TestProfile);
            BrowserTab a = vm.CreateNewTab("https://a.com")!;
            BrowserTab b = vm.CreateNewTab("https://b.com")!;

            vm.MuteTabsById(new HashSet<long> { a.Id });

            Assert.True(a.IsMuted);
            Assert.False(b.IsMuted);
        }
    }
}
