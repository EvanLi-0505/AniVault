using System;
using AniVault.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AniVault.ViewModels;

/// <summary>A top-level sidebar page and its selection state.</summary>
public sealed partial class NavItem(string key, string label, string icon, Action<INavigationService> navigate)
    : ObservableObject
{
    [ObservableProperty] private bool _isSelected;

    public string Key { get; } = key;
    public string Label { get; } = label;
    public string Icon { get; } = icon;
    public Action<INavigationService> Navigate { get; } = navigate;
    public bool IsLibrary => Key == "Library";
}
