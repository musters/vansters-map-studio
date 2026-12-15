using System.Collections.Generic;
using VanstersMapStudio.Core;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public class ViewModelTests
{
    [Fact]
    public void MainWindowTitleIsAvailableWithoutWpfStartup()
    {
        var viewModel = new MainWindowViewModel();

        Assert.Equal("Vansters Map Studio", viewModel.Title);
    }

    [Fact]
    public void SetPropertyPublishesTheNewValueOnlyWhenItChanges()
    {
        var viewModel = new TestViewModel();
        var changes = new List<(string? Name, int Value)>();
        viewModel.PropertyChanged += (_, args) => changes.Add((args.PropertyName, viewModel.Count));

        viewModel.Count = 1;
        viewModel.Count = 1;

        Assert.Equal((nameof(TestViewModel.Count), 1), Assert.Single(changes));
    }

    private sealed class TestViewModel : ObservableObject
    {
        private int _count;

        public int Count
        {
            get => _count;
            set => SetProperty(ref _count, value);
        }
    }
}
