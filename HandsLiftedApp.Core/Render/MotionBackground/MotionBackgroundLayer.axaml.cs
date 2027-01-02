using System;
using System.Reactive.Linq;
using Avalonia;
using Avalonia.Controls;
using ReactiveUI.Reactive;
using Avalonia.Threading;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Data.Models.Items;
using Serilog;

namespace HandsLiftedApp.Core.Render.MotionBackground
{
	/// <summary>
	/// Drives the one <see cref="MotionBackgroundPlayer"/> from the active playlist item, and shows the result like
	/// any other view. Only MainWindow has one.
	/// </summary>
	public partial class MotionBackgroundLayer : UserControl, IDisposable
	{
		private readonly MotionBackgroundPlayer _player = new();
		private IDisposable? _activeItemSubscription;
		private IDisposable? _activeItemPathSubscription;
		private IDisposable? _speedSubscription;

		private Item? _activeItem;

		/// <summary>
		/// Gets or sets the active playlist item bound to this motion background layer.
		/// </summary>
		public Item? ActiveItem
		{
			get => _activeItem;
			set => SetAndRaise(ActiveItemProperty, ref _activeItem, value);
		}

		public static readonly DirectProperty<MotionBackgroundLayer, Item?> ActiveItemProperty =
			AvaloniaProperty.RegisterDirect<MotionBackgroundLayer, Item?>(
				nameof(ActiveItem),
				o => o.ActiveItem,
				(o, v) => o.ActiveItem = v);

		public MotionBackgroundLayer()
		{
			InitializeComponent();
			_activeItemSubscription = this.GetObservable(ActiveItemProperty)
				.Subscribe(OnActiveItemChanged);
		}

		private void OnActiveItemChanged(Item? newItem)
		{
			_activeItemPathSubscription?.Dispose();
			_activeItemPathSubscription = null;

			var songItem = newItem as SongItemInstance;

			// Playback speed comes from the item's theme; follow live edits from the theme designer.
			_speedSubscription?.Dispose();
			_speedSubscription = null;
			var speedTheme = songItem?.ResolvedMotionTheme;
			_player.Speed = speedTheme?.MotionBackgroundSpeed ?? 1.0;
			if (speedTheme != null)
			{
				_speedSubscription = speedTheme
					.WhenAnyValue(t => t.MotionBackgroundSpeed)
					.Skip(1)
					.Subscribe(s => Dispatcher.UIThread.Post(() => _player.Speed = s));
			}

			var videoPath = songItem?.HasMotionBackground == true ? songItem.ResolvedMotionBackgroundVideoPath : null;
			Log.Debug("[MotionBg] Active item: {ItemType}, motion background: {Path}",
				newItem?.GetType().Name ?? "null", videoPath);
			_player.Show(videoPath);

			// Re-run when the item's video changes (e.g. edited in the song editor while it is live).
			if (songItem != null)
			{
				_activeItemPathSubscription = songItem
					.WhenAnyValue(x => x.ResolvedMotionBackgroundVideoPath)
					.Skip(1)
					.Subscribe(_ => Dispatcher.UIThread.Post(() => OnActiveItemChanged(newItem)));
			}
		}

		protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
		{
			base.OnDetachedFromVisualTree(e);
			Dispose();
		}

		public void Dispose()
		{
			_activeItemSubscription?.Dispose();
			_activeItemSubscription = null;
			_activeItemPathSubscription?.Dispose();
			_activeItemPathSubscription = null;
			_speedSubscription?.Dispose();
			_speedSubscription = null;
			_player.Dispose();
		}
	}
}
