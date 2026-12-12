// 2026-11-15：源码在编码修复时被写坏（UTF-8 被按 GBK 读回），已从 v0.5.42 的 DLL 重新反编译恢复；
// 行为与写坏前一致。反编译会留下 ((Type)this) 强转 / 数字枚举（(Anchor)17 之类），改 UI 时优先保行为。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Textures;
using osu.Framework.Graphics.Transforms;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using osu.Framework.Platform;
using osu.Framework.Text;
using osu.Framework.Utils;
using osu.Game.Graphics;
using osu.Game.Graphics.Containers;
using osu.Game.Graphics.Sprites;
using osu.Game.Graphics.UserInterface;
using osu.Game.Overlays;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace SwaetPet;

public class SwaetSidebar : CompositeDrawable, IHandleGlobalKeyboardInput, ISourceGeneratedDependencyActivator, ISourceGeneratedHandleInputCache, ISourceGeneratedLongRunningLoadCache
{
	private class InputShield : Container, ISourceGeneratedDependencyActivator, ISourceGeneratedHandleInputCache, ISourceGeneratedLongRunningLoadCache
	{
		public override bool HandlePositionalInput => true;

		Type ISourceGeneratedHandleInputCache.KnownType => typeof(InputShield);

		bool ISourceGeneratedHandleInputCache.RequestsPositionalInput => true;

		Type ISourceGeneratedLongRunningLoadCache.KnownType => typeof(InputShield);

		public InputShield()
		{
			this.RelativeSizeAxes = (Axes)0;
		}

		protected override bool OnMouseDown(MouseDownEvent e)
		{
			return true;
		}

		protected override void OnMouseUp(MouseUpEvent e)
		{
		}

		protected override bool OnHover(HoverEvent e)
		{
			return true;
		}

		protected override void OnHoverLost(HoverLostEvent e)
		{
			base.OnHoverLost(e);
		}

		protected override bool OnScroll(ScrollEvent e)
		{
			return true;
		}

		protected override bool OnDragStart(DragStartEvent e)
		{
			return true;
		}

		protected override void OnDrag(DragEvent e)
		{
		}

		protected override void OnDragEnd(DragEndEvent e)
		{
		}

		protected override bool OnClick(ClickEvent e)
		{
			return true;
		}

		protected override bool OnDoubleClick(DoubleClickEvent e)
		{
			return true;
		}

		public override void RegisterForDependencyActivation(IDependencyActivatorRegistry registry)
		{
			if (!registry.IsRegistered(typeof(InputShield)))
			{
				base.RegisterForDependencyActivation(registry);
				registry.Register(typeof(InputShield), (InjectDependencyDelegate)null, (CacheDependencyDelegate)null);
			}
		}
	}

	private class PanelBlocker : Container, ISourceGeneratedDependencyActivator, ISourceGeneratedHandleInputCache, ISourceGeneratedLongRunningLoadCache
	{
		Type ISourceGeneratedHandleInputCache.KnownType => typeof(PanelBlocker);

		bool ISourceGeneratedHandleInputCache.RequestsPositionalInput => true;

		Type ISourceGeneratedLongRunningLoadCache.KnownType => typeof(PanelBlocker);

		protected override bool OnMouseDown(MouseDownEvent e)
		{
			return true;
		}

		protected override void OnMouseUp(MouseUpEvent e)
		{
		}

		protected override bool OnHover(HoverEvent e)
		{
			return true;
		}

		protected override bool OnScroll(ScrollEvent e)
		{
			return true;
		}

		protected override bool OnDragStart(DragStartEvent e)
		{
			return true;
		}

		protected override bool OnClick(ClickEvent e)
		{
			return true;
		}

		protected override bool OnDoubleClick(DoubleClickEvent e)
		{
			return true;
		}

		public override void RegisterForDependencyActivation(IDependencyActivatorRegistry registry)
		{
			if (!registry.IsRegistered(typeof(PanelBlocker)))
			{
				base.RegisterForDependencyActivation(registry);
				registry.Register(typeof(PanelBlocker), (InjectDependencyDelegate)null, (CacheDependencyDelegate)null);
			}
		}
	}

	private class SidebarTabButton : ClickableContainer, ISourceGeneratedDependencyActivator, ISourceGeneratedHandleInputCache, ISourceGeneratedLongRunningLoadCache
	{
		private readonly SwaetSidebar owner;

		Type ISourceGeneratedHandleInputCache.KnownType => typeof(SidebarTabButton);

		bool ISourceGeneratedHandleInputCache.RequestsPositionalInput => true;

		Type ISourceGeneratedLongRunningLoadCache.KnownType => typeof(SidebarTabButton);

		public SidebarTabButton(SwaetSidebar owner)
		{
			//IL_003d: Unknown result type (might be due to invalid IL or missing references)
			//IL_0042: Unknown result type (might be due to invalid IL or missing references)
			//IL_004f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0058: Unknown result type (might be due to invalid IL or missing references)
			//IL_0070: Unknown result type (might be due to invalid IL or missing references)
			//IL_0075: Unknown result type (might be due to invalid IL or missing references)
			//IL_007a: Unknown result type (might be due to invalid IL or missing references)
			//IL_007f: Unknown result type (might be due to invalid IL or missing references)
			this.owner = owner;
			this.Action = owner.Toggle;
			this.Masking = true;
			this.CornerRadius = 8f;
			this.BorderThickness = 1f;
			this.BorderColour = (ColourInfo)(SwaetTheme.BorderStrong);
			this.EdgeEffect = new EdgeEffectParameters
			{
				Type = (EdgeEffectType)2,
				Radius = 18f,
				Colour = (SRGBColour)(new Color4((byte)0, (byte)0, (byte)0, (byte)120))
			};
		}

		protected override bool OnHover(HoverEvent e)
		{
			TransformableExtensions.ScaleTo<SidebarTabButton>(this, 1.06f, 160.0, (Easing)13);
			return true;
		}

		protected override void OnHoverLost(HoverLostEvent e)
		{
			TransformableExtensions.ScaleTo<SidebarTabButton>(this, 1f, 200.0, (Easing)13);
			base.OnHoverLost(e);
		}

		public override void RegisterForDependencyActivation(IDependencyActivatorRegistry registry)
		{
			if (!registry.IsRegistered(typeof(SidebarTabButton)))
			{
				base.RegisterForDependencyActivation(registry);
				registry.Register(typeof(SidebarTabButton), (InjectDependencyDelegate)null, (CacheDependencyDelegate)null);
			}
		}
	}

	private class SwaetScrollContainer : OsuScrollContainer, ISourceGeneratedDependencyActivator, ISourceGeneratedHandleInputCache, ISourceGeneratedLongRunningLoadCache
	{
		Type ISourceGeneratedHandleInputCache.KnownType => typeof(SwaetScrollContainer);

		bool ISourceGeneratedHandleInputCache.RequestsPositionalInput => true;

		bool ISourceGeneratedHandleInputCache.RequestsNonPositionalInput => true;

		Type ISourceGeneratedLongRunningLoadCache.KnownType => typeof(SwaetScrollContainer);

		public SwaetScrollContainer()
		{
			//IL_000e: Unknown result type (might be due to invalid IL or missing references)
			//IL_002c: Unknown result type (might be due to invalid IL or missing references)
			((Drawable)this.Scrollbar).Margin = new MarginPadding
			{
				Left = 2f,
				Right = 2f
			};
			((Drawable)this.Scrollbar).Width = 6f;
		}

		public override void RegisterForDependencyActivation(IDependencyActivatorRegistry registry)
		{
			if (!registry.IsRegistered(typeof(SwaetScrollContainer)))
			{
				base.RegisterForDependencyActivation(registry);
				registry.Register(typeof(SwaetScrollContainer), (InjectDependencyDelegate)null, (CacheDependencyDelegate)null);
			}
		}
	}

	private class SwaetTextBox : OsuTextBox, ISourceGeneratedDependencyActivator, ISourceGeneratedHandleInputCache, ISourceGeneratedLongRunningLoadCache
	{
		public Action<string>? OnSend { get; set; }

		public Action? OnEscape { get; set; }

		Type ISourceGeneratedHandleInputCache.KnownType => typeof(SwaetTextBox);

		bool ISourceGeneratedHandleInputCache.RequestsPositionalInput => true;

		bool ISourceGeneratedHandleInputCache.RequestsNonPositionalInput => true;

		Type ISourceGeneratedLongRunningLoadCache.KnownType => typeof(SwaetTextBox);

		public SwaetTextBox()
		{
			this.Masking = true;
			this.CornerRadius = 5f;
		}

		protected override bool OnKeyDown(KeyDownEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_0008: Invalid comparison between Unknown and I4
			if ((int)((KeyboardEvent)e).Key == 50)
			{
				OnEscape?.Invoke();
				return true;
			}
			return base.OnKeyDown(e);
		}

		protected override void LoadComplete()
		{
			//IL_000e: Unknown result type (might be due to invalid IL or missing references)
			//IL_0018: Expected Obj, but got Unknown
			base.LoadComplete();
			this.OnCommit += (TextBox _, bool _) =>
			{
				OnSend?.Invoke(this.Text);
			};
		}

		public void FocusInput()
		{
			//IL_000c: Unknown result type (might be due to invalid IL or missing references)
			//IL_0016: Expected Obj, but got Unknown
			try
			{
				IFocusManager containingFocusManager = this.GetContainingFocusManager();
				if (containingFocusManager != null)
				{
					containingFocusManager.ChangeFocus((Drawable)this);
				}
			}
			catch (Exception e)
			{
				SwaetLog.Warn(e, "侧边栏输入框聚焦失败（已忽略）");
			}
		}

		public void UnfocusInput()
		{
			try
			{
				if (this.HasFocus)
				{
					IFocusManager containingFocusManager = this.GetContainingFocusManager();
					if (containingFocusManager != null)
					{
						containingFocusManager.ChangeFocus((Drawable)null);
					}
				}
			}
			catch (Exception e)
			{
				SwaetLog.Warn(e, "侧边栏输入框取消焦点失败（已忽略）");
			}
		}

		public override void RegisterForDependencyActivation(IDependencyActivatorRegistry registry)
		{
			if (!registry.IsRegistered(typeof(SwaetTextBox)))
			{
				base.RegisterForDependencyActivation(registry);
				registry.Register(typeof(SwaetTextBox), (InjectDependencyDelegate)null, (CacheDependencyDelegate)null);
			}
		}
	}

	private class SwaetChatRow : CompositeDrawable, ISourceGeneratedDependencyActivator, ISourceGeneratedHandleInputCache, ISourceGeneratedLongRunningLoadCache
	{
		private readonly Drawable bubble;

		private readonly bool user;

		private readonly ChatMessage? message;

		private readonly Action<ChatMessage, Vector2>? contextRequested;

		public ChatMessage? Message => message;

		public override bool HandlePositionalInput => true;

		Type ISourceGeneratedHandleInputCache.KnownType => typeof(SwaetChatRow);

		bool ISourceGeneratedHandleInputCache.RequestsPositionalInput => true;

		Type ISourceGeneratedLongRunningLoadCache.KnownType => typeof(SwaetChatRow);

		public SwaetChatRow(Drawable bubble, bool user, ChatMessage? message, Action<ChatMessage, Vector2>? contextRequested)
		{
			this.bubble = bubble;
			this.user = user;
			this.message = message;
			this.contextRequested = contextRequested;
			this.RelativeSizeAxes = (Axes)1;
			this.AddInternal(bubble);
		}

		protected override bool OnMouseDown(MouseDownEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_0007: Invalid comparison between Unknown and I4
			//IL_0024: Unknown result type (might be due to invalid IL or missing references)
			if ((int)((MouseButtonEvent)e).Button == 2 && message != null)
			{
				contextRequested?.Invoke(message, ((UIEvent)e).ScreenSpaceMousePosition);
				return true;
			}
			return base.OnMouseDown(e);
		}

		protected override void Update()
		{
			base.Update();
			this.Height = bubble.DrawHeight + 8f;
			bubble.X = (user ? Math.Max(0f, this.DrawWidth - bubble.DrawWidth) : 0f);
		}

		public override void RegisterForDependencyActivation(IDependencyActivatorRegistry registry)
		{
			if (!registry.IsRegistered(typeof(SwaetChatRow)))
			{
				base.RegisterForDependencyActivation(registry);
				registry.Register(typeof(SwaetChatRow), (InjectDependencyDelegate)null, (CacheDependencyDelegate)null);
			}
		}
	}

	private class SwaetChatBubble : Container, ISourceGeneratedDependencyActivator, ISourceGeneratedHandleInputCache, ISourceGeneratedLongRunningLoadCache
	{
		Type ISourceGeneratedHandleInputCache.KnownType => typeof(SwaetChatBubble);

		Type ISourceGeneratedLongRunningLoadCache.KnownType => typeof(SwaetChatBubble);

		public SwaetChatBubble(string text, bool user, bool scene, float width, bool showName = true)
		{
			//IL_0047: Unknown result type (might be due to invalid IL or missing references)
			//IL_0040: Unknown result type (might be due to invalid IL or missing references)
			//IL_004c: Unknown result type (might be due to invalid IL or missing references)
			//IL_0053: Unknown result type (might be due to invalid IL or missing references)
			//IL_0058: Unknown result type (might be due to invalid IL or missing references)
			//IL_005f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0060: Unknown result type (might be due to invalid IL or missing references)
			//IL_0061: Unknown result type (might be due to invalid IL or missing references)
			//IL_0070: Expected Obj, but got Unknown
			//IL_0070: Unknown result type (might be due to invalid IL or missing references)
			//IL_0075: Unknown result type (might be due to invalid IL or missing references)
			//IL_007d: Unknown result type (might be due to invalid IL or missing references)
			//IL_0084: Expected Obj, but got Unknown
			//IL_0084: Unknown result type (might be due to invalid IL or missing references)
			//IL_008b: Expected Obj, but got Unknown
			//IL_008d: Unknown result type (might be due to invalid IL or missing references)
			//IL_00b7: Unknown result type (might be due to invalid IL or missing references)
			//IL_00b8: Unknown result type (might be due to invalid IL or missing references)
			//IL_00be: Expected Obj, but got Unknown
			//IL_00be: Unknown result type (might be due to invalid IL or missing references)
			//IL_00c9: Unknown result type (might be due to invalid IL or missing references)
			//IL_00d3: Expected Obj, but got Unknown
			//IL_00d4: Expected Obj, but got Unknown
			//IL_0156: Unknown result type (might be due to invalid IL or missing references)
			//IL_015b: Unknown result type (might be due to invalid IL or missing references)
			//IL_0165: Unknown result type (might be due to invalid IL or missing references)
			//IL_016f: Expected Obj, but got Unknown
			//IL_0176: Unknown result type (might be due to invalid IL or missing references)
			//IL_0180: Expected Obj, but got Unknown
			//IL_00ee: Unknown result type (might be due to invalid IL or missing references)
			//IL_00f3: Unknown result type (might be due to invalid IL or missing references)
			//IL_00f5: Unknown result type (might be due to invalid IL or missing references)
			//IL_00ff: Unknown result type (might be due to invalid IL or missing references)
			//IL_010a: Unknown result type (might be due to invalid IL or missing references)
			//IL_0114: Unknown result type (might be due to invalid IL or missing references)
			//IL_011f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0118: Unknown result type (might be due to invalid IL or missing references)
			//IL_0124: Unknown result type (might be due to invalid IL or missing references)
			//IL_0133: Expected Obj, but got Unknown
			this.Width = width;
			this.AutoSizeAxes = (Axes)2;
			this.Masking = true;
			this.CornerRadius = 10f;
			this.CornerExponent = 2f;
			this.BorderThickness = 0f;
			Color4 val = (user ? SwaetTheme.UserBubble : SwaetTheme.SwaetBubble);
			((Container<Drawable>)(object)this).Add((Drawable)new Box
			{
				RelativeSizeAxes = (Axes)3,
				Colour = (ColourInfo)(val)
			});
			FillFlowContainer val2 = new FillFlowContainer
			{
				Width = width
			};
			((Container<Drawable>)val2).AutoSizeAxes = (Axes)2;
			((FillFlowContainer<Drawable>)val2).Direction = (FillDirection)2;
			MarginPadding padding = default;
			padding.Vertical = 8f;
			padding.Left = 14f;
			padding.Right = 14f;
			((Container<Drawable>)val2).Padding = padding;
			((FillFlowContainer<Drawable>)val2).Spacing = new Vector2(0f, 2f);
			FillFlowContainer val3 = val2;
			if (showName)
			{
				string text2 = (user ? "你" : "swaet");
				((Container<Drawable>)(object)val3).Add((Drawable)new OsuSpriteText
				{
					Text = (LocalisableString)(text2),
					Font = SwaetTheme.Ui(9f, (FontWeight)600),
					Colour = (ColourInfo)(user ? SwaetTheme.PinkSoft : SwaetTheme.TextFaint)
				});
			}
			((Container<Drawable>)(object)val3).Add((Drawable)new SwaetSelectableText(text, Math.Max(60f, width - 28f), SwaetTheme.Chinese(13.5f, (FontWeight)400), SwaetTheme.Text));
			((Container<Drawable>)(object)this).Add((Drawable)val3);
		}

		public override void RegisterForDependencyActivation(IDependencyActivatorRegistry registry)
		{
			if (!registry.IsRegistered(typeof(SwaetChatBubble)))
			{
				base.RegisterForDependencyActivation(registry);
				registry.Register(typeof(SwaetChatBubble), (InjectDependencyDelegate)null, (CacheDependencyDelegate)null);
			}
		}
	}

	private class SwaetSelectableText : CompositeDrawable, ISourceGeneratedDependencyActivator, ISourceGeneratedHandleInputCache, ISourceGeneratedLongRunningLoadCache
	{
		private readonly struct WrappedCharacter(char character, int originalIndex)
		{
			public readonly char Character = character;

			public readonly int OriginalIndex = originalIndex;
		}

		private sealed class WrappedLine
		{
			public readonly List<WrappedCharacter> Characters = new List<WrappedCharacter>();

			public int StartOriginal;

			public bool HardBreak;
		}

		private readonly struct TextPoint(int line, int character)
		{
			public readonly int Line = line;

			public readonly int Char = character;
		}

		[Serializable]
		[CompilerGenerated]
		private sealed class GeneratedClosure
		{
			public static readonly GeneratedClosure __9 = new GeneratedClosure();

			public static InjectDependencyDelegate __9__40_0;

			internal void RegisterForDependencyActivation_b__40_0(object t, IReadOnlyDependencyContainer d)
			{
				((SwaetSelectableText)t).clipboard = SourceGeneratorUtils.GetDependency<Clipboard>(d, typeof(SwaetSelectableText), (string)null, (Type)null, true, true);
			}
		}

		[Serializable]
		[CompilerGenerated]
		private sealed class GeneratedClosure1
		{
			public static readonly GeneratedClosure1 __9 = new GeneratedClosure1();

			public static InjectDependencyDelegate __9__33_0;

			internal void RegisterForDependencyActivation_b__33_0(object t, IReadOnlyDependencyContainer d)
			{
				((SwaetSelectableText)t).clipboard = SourceGeneratorUtils.GetDependency<Clipboard>(d, typeof(SwaetSelectableText), (string)null, (Type)null, true, true);
			}
		}

		private const float line_height_ratio = 1.35f;

		private readonly string rawText;

		private readonly FillFlowContainer lines;

		private readonly List<SwaetTextLineRow> rows = new List<SwaetTextLineRow>();

		private TextPoint selectionStart;

		private TextPoint selectionEnd;

		private bool dragging;

		private bool selectionDirty;

		[Resolved]
		private Clipboard? clipboard { get; set; }

		public override bool AcceptsFocus => true;

		Type ISourceGeneratedHandleInputCache.KnownType => typeof(SwaetSelectableText);

		bool ISourceGeneratedHandleInputCache.RequestsPositionalInput => true;

		bool ISourceGeneratedHandleInputCache.RequestsNonPositionalInput => true;

		Type ISourceGeneratedLongRunningLoadCache.KnownType => typeof(SwaetSelectableText);

		public SwaetSelectableText(string text, float width, FontUsage font, Color4 colour)
		{
			//IL_0036: Unknown result type (might be due to invalid IL or missing references)
			//IL_003b: Unknown result type (might be due to invalid IL or missing references)
			//IL_0043: Expected Obj, but got Unknown
			//IL_005c: Unknown result type (might be due to invalid IL or missing references)
			//IL_0066: Expected Obj, but got Unknown
			//IL_00f5: Unknown result type (might be due to invalid IL or missing references)
			//IL_00f7: Unknown result type (might be due to invalid IL or missing references)
			//IL_011a: Unknown result type (might be due to invalid IL or missing references)
			//IL_0124: Expected Obj, but got Unknown
			rawText = text;
			float size = font.Size;
			float lineHeight = size * 1.35f;
			this.Width = width;
			this.AutoSizeAxes = (Axes)2;
			FillFlowContainer val = new FillFlowContainer
			{
				RelativeSizeAxes = (Axes)1
			};
			((Container<Drawable>)(object)val).AutoSizeAxes = (Axes)2;
			((FillFlowContainer<Drawable>)(object)val).Direction = (FillDirection)2;
			this.AddInternal((Drawable)(lines = val));
			foreach (WrappedLine item in wrapText(text, width, size))
			{
				List<WrappedCharacter> characters = item.Characters;
				char[] array = new char[characters.Count];
				int[] array2 = new int[characters.Count];
				for (int i = 0; i < characters.Count; i++)
				{
					array[i] = characters[i].Character;
					array2[i] = characters[i].OriginalIndex;
				}
				SwaetTextLineRow swaetTextLineRow = new SwaetTextLineRow(new string(array), array2, item.StartOriginal, width, font, lineHeight, colour);
				rows.Add(swaetTextLineRow);
				((Container<Drawable>)(object)lines).Add((Drawable)swaetTextLineRow);
			}
		}

		protected override void Update()
		{
			base.Update();
			if (selectionDirty)
			{
				selectionDirty = false;
				applySelection();
			}
		}

		protected override bool OnMouseDown(MouseDownEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_0015: Unknown result type (might be due to invalid IL or missing references)
			//IL_003f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0049: Expected Obj, but got Unknown
			if ((int)((MouseButtonEvent)e).Button != 0)
			{
				return false;
			}
			dragging = true;
			selectionStart = (selectionEnd = pointAt(((UIEvent)e).ScreenSpaceMousePosition));
			selectionDirty = true;
			try
			{
				IFocusManager containingFocusManager = this.GetContainingFocusManager();
				if (containingFocusManager != null)
				{
					containingFocusManager.ChangeFocus((Drawable)this);
				}
			}
			catch (Exception e2)
			{
				SwaetLog.Warn(e2, "聚焦文字选择层失败（已忽略）");
			}
			return true;
		}

		protected override bool OnDragStart(DragStartEvent e)
		{
			return dragging;
		}

		protected override void OnDrag(DragEvent e)
		{
			//IL_000b: Unknown result type (might be due to invalid IL or missing references)
			if (dragging)
			{
				selectionEnd = pointAt(((UIEvent)e).ScreenSpaceMousePosition);
				selectionDirty = true;
			}
		}

		protected override void OnDragEnd(DragEndEvent e)
		{
			dragging = false;
			base.OnDragEnd(e);
		}

		protected override void OnMouseUp(MouseUpEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			if ((int)((MouseButtonEvent)e).Button == 0)
			{
				dragging = false;
			}
		}

		protected override bool OnKeyDown(KeyDownEvent e)
		{
			//IL_0018: Unknown result type (might be due to invalid IL or missing references)
			//IL_001f: Invalid comparison between Unknown and I4
			//IL_002c: Unknown result type (might be due to invalid IL or missing references)
			//IL_0033: Invalid comparison between Unknown and I4
			bool flag = ((KeyboardEvent)e).IsPressed((Key)3) || ((KeyboardEvent)e).IsPressed((Key)4);
			if (flag && (int)((KeyboardEvent)e).Key == 85)
			{
				return copySelection();
			}
			if (flag && (int)((KeyboardEvent)e).Key == 83)
			{
				selectAll();
				return true;
			}
			return base.OnKeyDown(e);
		}

		private bool copySelection()
		{
			var (point, point2) = orderedSelection();
			if (point.Line == point2.Line && point.Char == point2.Char)
			{
				return false;
			}
			int num = originalIndexAt(point);
			int num2 = originalIndexAt(point2);
			if (num2 <= num)
			{
				return false;
			}
			string text = rawText.Substring(num, num2 - num);
			if (text.Length == 0)
			{
				return false;
			}
			try
			{
				if (clipboard == null)
				{
					SwaetLog.Warn("复制选中对话失败：拿不到系统剪贴板");
					return false;
				}
				clipboard.SetText(text);
				SwaetLog.Log($"已复制选中的对话（{text.Length} 字）");
				return true;
			}
			catch (Exception e)
			{
				SwaetLog.Warn(e, "复制选中对话失败（已忽略）");
				return false;
			}
		}

		private void selectAll()
		{
			if (rows.Count != 0)
			{
				selectionStart = new TextPoint(0, 0);
				int line = rows.Count - 1;
				List<SwaetTextLineRow> list = rows;
				selectionEnd = new TextPoint(line, list[list.Count - 1].OriginalIndices.Length);
				selectionDirty = true;
			}
		}

		private void applySelection()
		{
			(TextPoint start, TextPoint end) tuple = orderedSelection();
			TextPoint item = tuple.start;
			TextPoint item2 = tuple.end;
			for (int i = 0; i < rows.Count; i++)
			{
				int start = 0;
				int end = 0;
				if (i >= item.Line && i <= item2.Line)
				{
					start = ((i == item.Line) ? item.Char : 0);
					end = ((i == item2.Line) ? item2.Char : rows[i].OriginalIndices.Length);
				}
				rows[i].SetSelection(start, end);
			}
		}

		private (TextPoint start, TextPoint end) orderedSelection()
		{
			if (selectionStart.Line < selectionEnd.Line || (selectionStart.Line == selectionEnd.Line && selectionStart.Char <= selectionEnd.Char))
			{
				return (start: selectionStart, end: selectionEnd);
			}
			return (start: selectionEnd, end: selectionStart);
		}

		private int originalIndexAt(TextPoint point)
		{
			if (rows.Count == 0)
			{
				return 0;
			}
			SwaetTextLineRow swaetTextLineRow = rows[Math.Clamp(point.Line, 0, rows.Count - 1)];
			if (swaetTextLineRow.OriginalIndices.Length == 0)
			{
				return swaetTextLineRow.StartOriginal;
			}
			if (point.Char < swaetTextLineRow.OriginalIndices.Length)
			{
				return swaetTextLineRow.OriginalIndices[Math.Max(0, point.Char)];
			}
			return swaetTextLineRow.OriginalIndices[^1] + 1;
		}

		private TextPoint pointAt(Vector2 screenSpacePosition)
		{
			//IL_0019: Unknown result type (might be due to invalid IL or missing references)
			//IL_001a: Unknown result type (might be due to invalid IL or missing references)
			//IL_001f: Unknown result type (might be due to invalid IL or missing references)
			//IL_003e: Unknown result type (might be due to invalid IL or missing references)
			//IL_0058: Unknown result type (might be due to invalid IL or missing references)
			//IL_0095: Unknown result type (might be due to invalid IL or missing references)
			//IL_009c: Unknown result type (might be due to invalid IL or missing references)
			if (rows.Count == 0)
			{
				return default;
			}
			Vector2 val = this.ToLocalSpace(screenSpacePosition);
			int num = 0;
			float num2 = float.MaxValue;
			for (int i = 0; i < rows.Count; i++)
			{
				SwaetTextLineRow swaetTextLineRow = rows[i];
				float num3 = ((Drawable)swaetTextLineRow).DrawPosition.Y + ((Drawable)swaetTextLineRow).DrawHeight / 2f;
				float num4 = Math.Abs(val.Y - num3);
				if (num4 < num2)
				{
					num2 = num4;
					num = i;
				}
			}
			SwaetTextLineRow swaetTextLineRow2 = rows[num];
			float x = val.X - ((Drawable)swaetTextLineRow2).DrawPosition.X;
			return new TextPoint(num, swaetTextLineRow2.IndexAt(x));
		}

		private static List<WrappedLine> wrapText(string text, float width, float fontSize)
		{
			List<WrappedLine> list = new List<WrappedLine>
			{
				new WrappedLine
				{
					StartOriginal = 0
				}
			};
			float num = 0f;
			float num2 = Math.Max(40f, width);
			for (int i = 0; i < text.Length; i++)
			{
				char c = text[i];
				if (c == '\n')
				{
					list.Add(new WrappedLine
					{
						StartOriginal = i + 1,
						HardBreak = true
					});
					num = 0f;
					continue;
				}
				float num3 = ((c < '\u0080') ? (fontSize * 0.58f) : (fontSize * 1.05f));
				if (num > 0f && num + num3 > num2)
				{
					list.Add(new WrappedLine
					{
						StartOriginal = i
					});
					num = 0f;
				}
				list[list.Count - 1].Characters.Add(new WrappedCharacter(c, i));
				num += num3;
			}
			for (int j = 1; j < list.Count; j++)
			{
				WrappedLine wrappedLine = list[j];
				WrappedLine wrappedLine2 = list[j - 1];
				if (!wrappedLine.HardBreak && wrappedLine.Characters.Count != 0 && wrappedLine.Characters.Count <= 2 && wrappedLine2.Characters.Count > 4)
				{
					List<WrappedCharacter> characters = wrappedLine2.Characters;
					WrappedCharacter item = characters[characters.Count - 1];
					wrappedLine2.Characters.RemoveAt(wrappedLine2.Characters.Count - 1);
					wrappedLine.Characters.Insert(0, item);
					wrappedLine.StartOriginal = item.OriginalIndex;
				}
			}
			return list;
		}

		public override void RegisterForDependencyActivation(IDependencyActivatorRegistry registry)
		{
			//IL_0039: Unknown result type (might be due to invalid IL or missing references)
			//IL_003e: Unknown result type (might be due to invalid IL or missing references)
			//IL_0044: Expected Obj, but got Unknown
			if (registry.IsRegistered(typeof(SwaetSelectableText)))
			{
				return;
			}
			base.RegisterForDependencyActivation(registry);
			Type? typeFromHandle = typeof(SwaetSelectableText);
			InjectDependencyDelegate val = GeneratedClosure1.__9__33_0;
			if (val == null)
			{
				InjectDependencyDelegate val2 = (object t, IReadOnlyDependencyContainer d) =>
				{
					((SwaetSelectableText)t).clipboard = SourceGeneratorUtils.GetDependency<Clipboard>(d, typeof(SwaetSelectableText), (string)null, (Type)null, true, true);
				};
				GeneratedClosure1.__9__33_0 = val2;
				val = val2;
			}
			registry.Register(typeFromHandle, val, (CacheDependencyDelegate)null);
		}
	}

	private class SwaetTextLineRow : CompositeDrawable, ISourceGeneratedDependencyActivator, ISourceGeneratedHandleInputCache, ISourceGeneratedLongRunningLoadCache
	{
		private static readonly Color4 selection_colour;

		private readonly SwaetLineText text;

		private readonly Container highlights;

		private readonly float lineHeight;

		public readonly int[] OriginalIndices;

		public readonly int StartOriginal;

		public int Length => OriginalIndices.Length;

		Type ISourceGeneratedHandleInputCache.KnownType => typeof(SwaetTextLineRow);

		Type ISourceGeneratedLongRunningLoadCache.KnownType => typeof(SwaetTextLineRow);

		public SwaetTextLineRow(string lineText, int[] originalIndices, int startOriginal, float width, FontUsage font, float lineHeight, Color4 colour)
		{
			//IL_002e: Unknown result type (might be due to invalid IL or missing references)
			//IL_0033: Unknown result type (might be due to invalid IL or missing references)
			//IL_003a: Unknown result type (might be due to invalid IL or missing references)
			//IL_003c: Expected Obj, but got Unknown
			//IL_0041: Expected Obj, but got Unknown
			//IL_0042: Unknown result type (might be due to invalid IL or missing references)
			//IL_004c: Expected Obj, but got Unknown
			//IL_0054: Unknown result type (might be due to invalid IL or missing references)
			//IL_005f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0067: Unknown result type (might be due to invalid IL or missing references)
			//IL_0069: Unknown result type (might be due to invalid IL or missing references)
			//IL_008d: Unknown result type (might be due to invalid IL or missing references)
			//IL_0097: Expected Obj, but got Unknown
			OriginalIndices = originalIndices;
			StartOriginal = startOriginal;
			this.lineHeight = lineHeight;
			this.Width = width;
			this.Height = lineHeight;
			Container val = new Container
			{
				RelativeSizeAxes = (Axes)3
			};
			Container val2 = val;
			highlights = val;
			this.AddInternal((Drawable)val2);
			SwaetLineText swaetLineText = new SwaetLineText();
			((SpriteText)swaetLineText).Text = (LocalisableString)(lineText);
			((SpriteText)swaetLineText).Font = font;
			((Drawable)swaetLineText).Colour = (ColourInfo)(colour);
			((Drawable)swaetLineText).Width = width;
			((SpriteText)swaetLineText).AllowMultiline = false;
			this.AddInternal((Drawable)(text = swaetLineText));
		}

		public float CaretX(int index)
		{
			return text.CaretX(index);
		}

		public int IndexAt(float x)
		{
			return text.IndexAt(x);
		}

		public void SetSelection(int start, int end)
		{
			//IL_0063: Unknown result type (might be due to invalid IL or missing references)
			//IL_0068: Unknown result type (might be due to invalid IL or missing references)
			//IL_006f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0079: Unknown result type (might be due to invalid IL or missing references)
			//IL_0083: Unknown result type (might be due to invalid IL or missing references)
			//IL_008d: Unknown result type (might be due to invalid IL or missing references)
			//IL_008e: Unknown result type (might be due to invalid IL or missing references)
			//IL_0093: Unknown result type (might be due to invalid IL or missing references)
			//IL_00a2: Expected Obj, but got Unknown
			((Container<Drawable>)(object)highlights).Clear();
			start = Math.Clamp(start, 0, Length);
			end = Math.Clamp(end, 0, Length);
			if (end > start)
			{
				float num = text.CaretX(start);
				float num2 = text.CaretX(end);
				if (num2 <= num)
				{
					num2 = num + 2f;
				}
				((Container<Drawable>)(object)highlights).Add((Drawable)new Box
				{
					Position = new Vector2(num, 0f),
					Size = new Vector2(num2 - num, lineHeight),
					Colour = (ColourInfo)(selection_colour)
				});
			}
		}

		static SwaetTextLineRow()
		{
			//IL_000e: Unknown result type (might be due to invalid IL or missing references)
			//IL_0013: Unknown result type (might be due to invalid IL or missing references)
			selection_colour = new Color4(byte.MaxValue, (byte)118, (byte)178, (byte)86);
		}

		public override void RegisterForDependencyActivation(IDependencyActivatorRegistry registry)
		{
			if (!registry.IsRegistered(typeof(SwaetTextLineRow)))
			{
				base.RegisterForDependencyActivation(registry);
				registry.Register(typeof(SwaetTextLineRow), (InjectDependencyDelegate)null, (CacheDependencyDelegate)null);
			}
		}
	}

	private class SwaetLineText : SpriteText, ISourceGeneratedDependencyActivator, ISourceGeneratedHandleInputCache, ISourceGeneratedLongRunningLoadCache
	{
		private TextBuilder? builder;

		public IReadOnlyList<TextBuilderGlyph> Glyphs
		{
			get
			{
				_ = this.Height;
				IReadOnlyList<TextBuilderGlyph> readOnlyList = builder?.Characters;
				return readOnlyList ?? Array.Empty<TextBuilderGlyph>();
			}
		}

		Type ISourceGeneratedHandleInputCache.KnownType => typeof(SwaetLineText);

		Type ISourceGeneratedLongRunningLoadCache.KnownType => typeof(SwaetLineText);

		protected override TextBuilder CreateTextBuilder(ITexturedGlyphLookupStore store)
		{
			builder = base.CreateTextBuilder(store);
			return builder;
		}

		public float CaretX(int index)
		{
			//IL_0053: Unknown result type (might be due to invalid IL or missing references)
			//IL_0058: Unknown result type (might be due to invalid IL or missing references)
			//IL_005b: Unknown result type (might be due to invalid IL or missing references)
			//IL_0060: Unknown result type (might be due to invalid IL or missing references)
			//IL_002b: Unknown result type (might be due to invalid IL or missing references)
			//IL_0030: Unknown result type (might be due to invalid IL or missing references)
			//IL_0033: Unknown result type (might be due to invalid IL or missing references)
			//IL_0038: Unknown result type (might be due to invalid IL or missing references)
			IReadOnlyList<TextBuilderGlyph> glyphs = Glyphs;
			if (index <= 0 || glyphs.Count == 0)
			{
				return 0f;
			}
			RectangleF drawRectangle;
			if (index >= glyphs.Count)
			{
				TextBuilderGlyph val = glyphs[glyphs.Count - 1];
				drawRectangle = val.DrawRectangle;
				return drawRectangle.Left - val.XOffset + val.XAdvance;
			}
			TextBuilderGlyph val2 = glyphs[index];
			drawRectangle = val2.DrawRectangle;
			return drawRectangle.Left - val2.XOffset;
		}

		public int IndexAt(float x)
		{
			IReadOnlyList<TextBuilderGlyph> glyphs = Glyphs;
			if (glyphs.Count == 0 || x <= 0f)
			{
				return 0;
			}
			for (int i = 0; i < glyphs.Count; i++)
			{
				float num = (CaretX(i) + CaretX(i + 1)) / 2f;
				if (x < num)
				{
					return i;
				}
			}
			return glyphs.Count;
		}

		public override void RegisterForDependencyActivation(IDependencyActivatorRegistry registry)
		{
			if (!registry.IsRegistered(typeof(SwaetLineText)))
			{
				base.RegisterForDependencyActivation(registry);
				registry.Register(typeof(SwaetLineText), (InjectDependencyDelegate)null, (CacheDependencyDelegate)null);
			}
		}
	}

	private class SwaetMessageMenu : CompositeDrawable, ISourceGeneratedDependencyActivator, ISourceGeneratedHandleInputCache, ISourceGeneratedLongRunningLoadCache
	{
		private readonly Container menu;

		private ChatMessage? message;

		private Action<ChatMessage>? recallAction;

		private Action<ChatMessage>? quoteAction;

		public bool IsOpen
		{
			get
			{
				if (this.IsPresent)
				{
					return this.Alpha > 0.01f;
				}
				return false;
			}
		}

		Type ISourceGeneratedHandleInputCache.KnownType => typeof(SwaetMessageMenu);

		Type ISourceGeneratedLongRunningLoadCache.KnownType => typeof(SwaetMessageMenu);

		public SwaetMessageMenu()
		{
			//IL_0018: Unknown result type (might be due to invalid IL or missing references)
			//IL_001e: Expected Obj, but got Unknown
			//IL_0077: Unknown result type (might be due to invalid IL or missing references)
			//IL_007c: Unknown result type (might be due to invalid IL or missing references)
			//IL_008e: Unknown result type (might be due to invalid IL or missing references)
			//IL_0097: Unknown result type (might be due to invalid IL or missing references)
			//IL_00b2: Unknown result type (might be due to invalid IL or missing references)
			//IL_00b7: Unknown result type (might be due to invalid IL or missing references)
			//IL_00bc: Unknown result type (might be due to invalid IL or missing references)
			//IL_00cd: Unknown result type (might be due to invalid IL or missing references)
			//IL_00d2: Unknown result type (might be due to invalid IL or missing references)
			//IL_00d7: Unknown result type (might be due to invalid IL or missing references)
			//IL_00eb: Unknown result type (might be due to invalid IL or missing references)
			//IL_00f0: Unknown result type (might be due to invalid IL or missing references)
			//IL_00f7: Unknown result type (might be due to invalid IL or missing references)
			//IL_0103: Unknown result type (might be due to invalid IL or missing references)
			//IL_0108: Unknown result type (might be due to invalid IL or missing references)
			//IL_0113: Expected Obj, but got Unknown
			//IL_011f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0124: Unknown result type (might be due to invalid IL or missing references)
			//IL_012b: Unknown result type (might be due to invalid IL or missing references)
			//IL_0132: Expected Obj, but got Unknown
			//IL_0132: Unknown result type (might be due to invalid IL or missing references)
			//IL_0139: Expected Obj, but got Unknown
			//IL_0139: Unknown result type (might be due to invalid IL or missing references)
			//IL_013f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0149: Expected Obj, but got Unknown
			//IL_0149: Unknown result type (might be due to invalid IL or missing references)
			//IL_0154: Unknown result type (might be due to invalid IL or missing references)
			//IL_015e: Expected Obj, but got Unknown
			//IL_015f: Expected Obj, but got Unknown
			//IL_0165: Unknown result type (might be due to invalid IL or missing references)
			//IL_0186: Unknown result type (might be due to invalid IL or missing references)
			//IL_0190: Expected Obj, but got Unknown
			//IL_0196: Unknown result type (might be due to invalid IL or missing references)
			//IL_01b7: Unknown result type (might be due to invalid IL or missing references)
			//IL_01c1: Expected Obj, but got Unknown
			//IL_01cd: Unknown result type (might be due to invalid IL or missing references)
			//IL_01d7: Expected Obj, but got Unknown
			//IL_01f5: Unknown result type (might be due to invalid IL or missing references)
			//IL_01ff: Expected Obj, but got Unknown
			//IL_0206: Unknown result type (might be due to invalid IL or missing references)
			//IL_0210: Expected Obj, but got Unknown
			this.RelativeSizeAxes = (Axes)3;
			this.Alpha = 0f;
			Container val = new Container();
			((Drawable)val).Width = 232f;
			((Container<Drawable>)(object)val).AutoSizeAxes = (Axes)2;
			((Container<Drawable>)(object)val).Masking = true;
			((Container<Drawable>)(object)val).CornerRadius = 12f;
			((Container<Drawable>)(object)val).CornerExponent = 2.2f;
			((Container<Drawable>)(object)val).BorderThickness = 1f;
			((Container<Drawable>)(object)val).BorderColour = (ColourInfo)(SwaetTheme.BorderStrong);
			((Container<Drawable>)(object)val).EdgeEffect = new EdgeEffectParameters
			{
				Type = (EdgeEffectType)2,
				Radius = 20f,
				Colour = (SRGBColour)(new Color4((byte)0, (byte)0, (byte)0, (byte)160)),
				Offset = new Vector2(0f, 5f)
			};
			((Container<Drawable>)(object)val).Children = new Drawable[1] { (Drawable)new Box
			{
				RelativeSizeAxes = (Axes)3,
				Colour = (ColourInfo)(new Color4((byte)20, (byte)10, (byte)17, (byte)252))
			} };
			menu = val;
			FillFlowContainer val2 = new FillFlowContainer
			{
				RelativeSizeAxes = (Axes)1
			};
			((Container<Drawable>)val2).AutoSizeAxes = (Axes)2;
			((FillFlowContainer<Drawable>)val2).Direction = (FillDirection)2;
			((Container<Drawable>)val2).Padding = new MarginPadding(5f);
			((FillFlowContainer<Drawable>)val2).Spacing = new Vector2(0f, 3f);
			FillFlowContainer val3 = val2;
			((Container<Drawable>)(object)val3).Add((Drawable)new SwaetMenuButton(OsuIcon.Undo, "撤回并回退", "删除这条及之后的对话", () =>
			{
				invoke(ref recallAction);
			}, danger: true));
			((Container<Drawable>)(object)val3).Add((Drawable)new SwaetMenuButton(OsuIcon.Chat, "引用这条", "她下一句会围绕它回答", () =>
			{
				invoke(ref quoteAction);
			}));
			((Container<Drawable>)(object)menu).Add((Drawable)val3);
			this.AddInternal((Drawable)new MenuDismissLayer(Close, (Vector2 position) =>
			{
				//IL_0006: Unknown result type (might be due to invalid IL or missing references)
				return ((Drawable)menu).ReceivePositionalInputAt(position);
			}));
			this.AddInternal((Drawable)menu);
		}

		public void ShowAt(Vector2 screenSpacePosition, ChatMessage source, Action<ChatMessage> recall, Action<ChatMessage> quote)
		{
			//IL_0028: Unknown result type (might be due to invalid IL or missing references)
			//IL_0029: Unknown result type (might be due to invalid IL or missing references)
			//IL_002e: Unknown result type (might be due to invalid IL or missing references)
			//IL_009b: Unknown result type (might be due to invalid IL or missing references)
			message = source;
			recallAction = recall;
			quoteAction = quote;
			this.Show();
			this.Alpha = 1f;
			Vector2 val = this.ToLocalSpace(screenSpacePosition);
			float num = Math.Clamp(val.X + 4f, 8f, Math.Max(8f, this.DrawWidth - ((Drawable)menu).Width - 8f));
			float num2 = Math.Clamp(val.Y + 4f, 8f, Math.Max(8f, this.DrawHeight - 112f));
			((Drawable)menu).Position = new Vector2(num, num2);
		}

		private void invoke(ref Action<ChatMessage>? action)
		{
			ChatMessage chatMessage = message;
			Action<ChatMessage> action2 = action;
			Close();
			if (chatMessage != null)
			{
				action2?.Invoke(chatMessage);
			}
		}

		public void Close()
		{
			if (this.IsPresent)
			{
				message = null;
				recallAction = null;
				quoteAction = null;
				this.Alpha = 0f;
				this.Hide();
			}
		}

		public override void RegisterForDependencyActivation(IDependencyActivatorRegistry registry)
		{
			if (!registry.IsRegistered(typeof(SwaetMessageMenu)))
			{
				base.RegisterForDependencyActivation(registry);
				registry.Register(typeof(SwaetMessageMenu), (InjectDependencyDelegate)null, (CacheDependencyDelegate)null);
			}
		}
	}

	private class MenuDismissLayer : CompositeDrawable, ISourceGeneratedDependencyActivator, ISourceGeneratedHandleInputCache, ISourceGeneratedLongRunningLoadCache
	{
		private readonly Action close;

		private readonly Func<Vector2, bool> isInside;

		public override bool HandlePositionalInput => true;

		Type ISourceGeneratedHandleInputCache.KnownType => typeof(MenuDismissLayer);

		bool ISourceGeneratedHandleInputCache.RequestsPositionalInput => true;

		Type ISourceGeneratedLongRunningLoadCache.KnownType => typeof(MenuDismissLayer);

		public MenuDismissLayer(Action close, Func<Vector2, bool> isInside)
		{
			this.close = close;
			this.isInside = isInside;
			this.RelativeSizeAxes = (Axes)3;
		}

		protected override bool OnMouseDown(MouseDownEvent e)
		{
			//IL_0007: Unknown result type (might be due to invalid IL or missing references)
			if (isInside(((UIEvent)e).ScreenSpaceMousePosition))
			{
				return false;
			}
			close();
			return true;
		}

		protected override bool OnScroll(ScrollEvent e)
		{
			return true;
		}

		public override void RegisterForDependencyActivation(IDependencyActivatorRegistry registry)
		{
			if (!registry.IsRegistered(typeof(MenuDismissLayer)))
			{
				base.RegisterForDependencyActivation(registry);
				registry.Register(typeof(MenuDismissLayer), (InjectDependencyDelegate)null, (CacheDependencyDelegate)null);
			}
		}
	}

	private class SwaetMenuButton : ClickableContainer, ISourceGeneratedDependencyActivator, ISourceGeneratedHandleInputCache, ISourceGeneratedLongRunningLoadCache
	{
		private readonly Container background;

		private readonly Color4 normal;

		private readonly Color4 hover;

		private readonly Action action;

		Type ISourceGeneratedHandleInputCache.KnownType => typeof(SwaetMenuButton);

		bool ISourceGeneratedHandleInputCache.RequestsPositionalInput => true;

		Type ISourceGeneratedLongRunningLoadCache.KnownType => typeof(SwaetMenuButton);

		public SwaetMenuButton(IconUsage icon, string title, string hint, Action action, bool danger = false)
		{
			//IL_007e: Unknown result type (might be due to invalid IL or missing references)
			//IL_006c: Unknown result type (might be due to invalid IL or missing references)
			//IL_0083: Unknown result type (might be due to invalid IL or missing references)
			//IL_00ad: Unknown result type (might be due to invalid IL or missing references)
			//IL_009b: Unknown result type (might be due to invalid IL or missing references)
			//IL_00b2: Unknown result type (might be due to invalid IL or missing references)
			//IL_00b7: Unknown result type (might be due to invalid IL or missing references)
			//IL_00bc: Unknown result type (might be due to invalid IL or missing references)
			//IL_00c4: Expected Obj, but got Unknown
			//IL_00d8: Unknown result type (might be due to invalid IL or missing references)
			//IL_00dd: Unknown result type (might be due to invalid IL or missing references)
			//IL_00e8: Unknown result type (might be due to invalid IL or missing references)
			//IL_00ed: Unknown result type (might be due to invalid IL or missing references)
			//IL_00f4: Unknown result type (might be due to invalid IL or missing references)
			//IL_00f5: Unknown result type (might be due to invalid IL or missing references)
			//IL_00fa: Unknown result type (might be due to invalid IL or missing references)
			//IL_0109: Expected Obj, but got Unknown
			//IL_0119: Unknown result type (might be due to invalid IL or missing references)
			//IL_0123: Expected Obj, but got Unknown
			//IL_0123: Unknown result type (might be due to invalid IL or missing references)
			//IL_0128: Unknown result type (might be due to invalid IL or missing references)
			//IL_0130: Unknown result type (might be due to invalid IL or missing references)
			//IL_0138: Unknown result type (might be due to invalid IL or missing references)
			//IL_0143: Unknown result type (might be due to invalid IL or missing references)
			//IL_014d: Unknown result type (might be due to invalid IL or missing references)
			//IL_0154: Expected Obj, but got Unknown
			//IL_0154: Unknown result type (might be due to invalid IL or missing references)
			//IL_015b: Expected Obj, but got Unknown
			//IL_015b: Unknown result type (might be due to invalid IL or missing references)
			//IL_0166: Unknown result type (might be due to invalid IL or missing references)
			//IL_0170: Expected Obj, but got Unknown
			//IL_0171: Expected Obj, but got Unknown
			//IL_0177: Unknown result type (might be due to invalid IL or missing references)
			//IL_017c: Unknown result type (might be due to invalid IL or missing references)
			//IL_017d: Unknown result type (might be due to invalid IL or missing references)
			//IL_0183: Unknown result type (might be due to invalid IL or missing references)
			//IL_0189: Unknown result type (might be due to invalid IL or missing references)
			//IL_0193: Unknown result type (might be due to invalid IL or missing references)
			//IL_01b3: Unknown result type (might be due to invalid IL or missing references)
			//IL_0198: Unknown result type (might be due to invalid IL or missing references)
			//IL_01b8: Unknown result type (might be due to invalid IL or missing references)
			//IL_01c2: Unknown result type (might be due to invalid IL or missing references)
			//IL_01ca: Unknown result type (might be due to invalid IL or missing references)
			//IL_01d7: Expected Obj, but got Unknown
			//IL_01d7: Unknown result type (might be due to invalid IL or missing references)
			//IL_01dc: Unknown result type (might be due to invalid IL or missing references)
			//IL_01e3: Expected Obj, but got Unknown
			//IL_01e3: Unknown result type (might be due to invalid IL or missing references)
			//IL_01ea: Expected Obj, but got Unknown
			//IL_01ea: Unknown result type (might be due to invalid IL or missing references)
			//IL_01f5: Unknown result type (might be due to invalid IL or missing references)
			//IL_01ff: Expected Obj, but got Unknown
			//IL_01ff: Unknown result type (might be due to invalid IL or missing references)
			//IL_0207: Unknown result type (might be due to invalid IL or missing references)
			//IL_0210: Expected Obj, but got Unknown
			//IL_023b: Unknown result type (might be due to invalid IL or missing references)
			//IL_0220: Unknown result type (might be due to invalid IL or missing references)
			//IL_024f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0259: Expected Obj, but got Unknown
			//IL_0265: Unknown result type (might be due to invalid IL or missing references)
			//IL_0279: Unknown result type (might be due to invalid IL or missing references)
			//IL_0283: Expected Obj, but got Unknown
			//IL_028a: Unknown result type (might be due to invalid IL or missing references)
			//IL_0294: Expected Obj, but got Unknown
			//IL_029b: Unknown result type (might be due to invalid IL or missing references)
			//IL_02a5: Expected Obj, but got Unknown
			this.action = action;
			this.Action = () =>
			{
			};
			this.RelativeSizeAxes = (Axes)1;
			this.Height = 44f;
			this.Masking = true;
			this.CornerRadius = 9f;
			normal = (danger ? new Color4(byte.MaxValue, (byte)86, (byte)112, (byte)20) : new Color4(byte.MaxValue, (byte)240, (byte)247, (byte)8));
			hover = (danger ? new Color4(byte.MaxValue, (byte)86, (byte)112, (byte)58) : new Color4(byte.MaxValue, (byte)102, (byte)170, (byte)42));
			Container val = new Container
			{
				RelativeSizeAxes = (Axes)3
			};
			((Container<Drawable>)(object)val).Masking = true;
			((Container<Drawable>)(object)val).CornerRadius = 9f;
			((Drawable)val).Colour = (ColourInfo)(normal);
			((Container<Drawable>)(object)val).Child = (Drawable)new Box
			{
				RelativeSizeAxes = (Axes)3,
				Colour = (ColourInfo)(Color4.White)
			};
			Container val2 = val;
			background = val;
			((Container<Drawable>)(object)this).Add((Drawable)val2);
			FillFlowContainer val3 = new FillFlowContainer
			{
				Anchor = (Anchor)10,
				Origin = (Anchor)10,
				Position = new Vector2(10f, 0f)
			};
			((Container<Drawable>)val3).AutoSizeAxes = (Axes)3;
			((FillFlowContainer<Drawable>)val3).Direction = (FillDirection)1;
			((FillFlowContainer<Drawable>)val3).Spacing = new Vector2(9f, 0f);
			FillFlowContainer val4 = val3;
			((Container<Drawable>)(object)val4).Add((Drawable)new SpriteIcon
			{
				Icon = icon,
				Size = new Vector2(14f),
				Colour = (ColourInfo)((Color4)(danger ? new Color4(byte.MaxValue, (byte)142, (byte)160, byte.MaxValue) : SwaetTheme.PinkSoft)),
				Anchor = (Anchor)10,
				Origin = (Anchor)10
			});
			FillFlowContainer val5 = new FillFlowContainer();
			((Container<Drawable>)val5).AutoSizeAxes = (Axes)3;
			((FillFlowContainer<Drawable>)val5).Direction = (FillDirection)2;
			((FillFlowContainer<Drawable>)val5).Spacing = new Vector2(0f, 0f);
			((Drawable)val5).Anchor = (Anchor)10;
			((Drawable)val5).Origin = (Anchor)10;
			FillFlowContainer val6 = val5;
			((Container<Drawable>)(object)val6).Add((Drawable)SwaetTheme.Label(title, 12f, (Color4)(danger ? new Color4(byte.MaxValue, (byte)180, (byte)190, byte.MaxValue) : SwaetTheme.Text), (FontWeight)600));
			((Container<Drawable>)(object)val6).Add((Drawable)SwaetTheme.Label(hint, 9f, SwaetTheme.TextFaint, (FontWeight)500));
			((Container<Drawable>)(object)val4).Add((Drawable)val6);
			((Container<Drawable>)(object)this).Add((Drawable)val4);
		}

		protected override bool OnMouseDown(MouseDownEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			if ((int)((MouseButtonEvent)e).Button != 0)
			{
				return false;
			}
			action();
			return true;
		}

		protected override bool OnHover(HoverEvent e)
		{
			//IL_0007: Unknown result type (might be due to invalid IL or missing references)
			//IL_000c: Unknown result type (might be due to invalid IL or missing references)
			TransformableExtensions.FadeColour<Container>(background, (ColourInfo)(hover), 120.0, (Easing)13);
			return true;
		}

		protected override void OnHoverLost(HoverLostEvent e)
		{
			//IL_0007: Unknown result type (might be due to invalid IL or missing references)
			//IL_000c: Unknown result type (might be due to invalid IL or missing references)
			TransformableExtensions.FadeColour<Container>(background, (ColourInfo)(normal), 150.0, (Easing)13);
			base.OnHoverLost(e);
		}

		public override void RegisterForDependencyActivation(IDependencyActivatorRegistry registry)
		{
			if (!registry.IsRegistered(typeof(SwaetMenuButton)))
			{
				base.RegisterForDependencyActivation(registry);
				registry.Register(typeof(SwaetMenuButton), (InjectDependencyDelegate)null, (CacheDependencyDelegate)null);
			}
		}
	}

	[Serializable]
	[CompilerGenerated]
	private sealed class GeneratedClosure
	{
		public static readonly GeneratedClosure __9 = new GeneratedClosure();

		public static Func<ChatMessage, bool> __9__163_1;

		public static Action<SpriteText> __9__179_0;

		public static InjectDependencyDelegate __9__180_0;

		internal bool RefreshConversation_b__163_1(ChatMessage m)
		{
			if (m.IsUser)
			{
				return !m.IsScene;
			}
			return true;
		}

		internal void buildHistory_b__179_0(SpriteText t)
		{
			//IL_000b: Unknown result type (might be due to invalid IL or missing references)
			t.Font = SwaetTheme.Chinese(12.5f, (FontWeight)500);
		}

		internal void RegisterForDependencyActivation_b__180_0(object t, IReadOnlyDependencyContainer d)
		{
			((SwaetSidebar)t).nativeSettings = SourceGeneratorUtils.GetDependency<SettingsOverlay>(d, typeof(SwaetSidebar), (string)null, (Type)null, true, true);
			((SwaetSidebar)t).renderer = SourceGeneratorUtils.GetDependency<IRenderer>(d, typeof(SwaetSidebar), (string)null, (Type)null, false, true);
			((SwaetSidebar)t).load();
		}
	}

	[Serializable]
	[CompilerGenerated]
	private sealed class GeneratedClosure2
	{
		public static readonly GeneratedClosure2 __9 = new GeneratedClosure2();

		public static Func<ChatMessage, bool> __9__163_1;

		public static Action<SpriteText> __9__179_0;

		public static InjectDependencyDelegate __9__180_0;

		internal bool RefreshConversation_b__163_1(ChatMessage m)
		{
			if (m.IsUser)
			{
				return !m.IsScene;
			}
			return true;
		}

		internal void buildHistory_b__179_0(SpriteText t)
		{
			//IL_000b: Unknown result type (might be due to invalid IL or missing references)
			t.Font = SwaetTheme.Chinese(12.5f, (FontWeight)500);
		}

		internal void RegisterForDependencyActivation_b__180_0(object t, IReadOnlyDependencyContainer d)
		{
			((SwaetSidebar)t).nativeSettings = SourceGeneratorUtils.GetDependency<SettingsOverlay>(d, typeof(SwaetSidebar), (string)null, (Type)null, true, true);
			((SwaetSidebar)t).renderer = SourceGeneratorUtils.GetDependency<IRenderer>(d, typeof(SwaetSidebar), (string)null, (Type)null, false, true);
			((SwaetSidebar)t).load();
		}
	}

	private readonly SwaetConfig config;

	private SwaetTextures textures;

	private Container inputShield;

	private Container panel;

	private Container header;

	private Container hero;

	private Container body;

	private Container composer;

	private Container footer;

	private Container tab;

	private Container quoteBar;

	private OsuSpriteText quoteBarText;

	private SwaetMessageMenu messageMenu;

	private ChatMessage? quotedMessage;

	private SwaetIconButton fullscreenButton;

	private bool fullscreen;

	private OsuScrollContainer chatScroll;

	private FillFlowContainer chatFlow;

	private Container emptyState;

	private OsuScrollContainer historyScroll;

	private FillFlowContainer historyFlow;

	private Container historyView;

	private bool historyOpen;

	private Sprite petSprite;

	private Container avatar;

	private OsuSpriteText avatarHint;

	private OsuSpriteText greeting;

	private OsuSpriteText statusLine;

	private OsuSpriteText favorText;

	private SwaetPill onlinePill;
	private SwaetPill moodPill;

	private bool hasLastMessage;

	private bool lastMessageWasUser;

	private Box favorFill;

	private FillFlowContainer brandFlow;

	private FillFlowContainer metaFlow;

	private OsuSpriteText thinkingText;

	private SwaetTextBox input;

	private SwaetIconButton historyButton;

	private SpriteText tabChevron;

	private SwaetSettingsSidebar settingsSidebar;

	private PetOverlay? portraitOverlay;

	private SwaetMusicPlayer musicPlayer;

	private SwaetMusicBar musicBar;

	private Container musicHost;

	private SwaetDiscButton musicDisc;

	private const double avatar_pet_global_cooldown = 3500.0;

	private const double avatar_pet_part_cooldown = 7000.0;

	private const double avatar_pet_min_ms = 380.0;

	private const int avatar_pet_direction_changes = 1;

	private double avatarStrokeDistance;

	private Vector2? lastAvatarStrokeSample;

	private string? avatarStrokePart;

	private double avatarStrokeStartedAt;

	private int avatarStrokeDirectionChanges;

	private int avatarLastSignX;

	private int avatarLastSignY;

	private double avatarLastPetTime;

	private readonly Dictionary<string, double> avatarLastPartPetTime = new Dictionary<string, double>();

	private bool avatarHovered;

	private bool lastEscapePressed;

	private bool ignoreEscapeUntilRelease;

	private bool lastLeftPressed;

	private double openedAt;

	private Vector2 panelPosition;

	private Vector2 panelSize;

	private bool layoutDirty = true;

	private double thinkingUntil;

	private bool nativeOpenPending;

	private double lastLayoutWidth;

	private double lastLayoutHeight;

	private bool lastDockRight;

	private Vector2 lastTabTarget = new Vector2(-1f, -1f);

	private const float tab_width = 26f;

	private const float tab_height = 64f;

	private const float tab_edge_overshoot = 6f;

	private const float footer_height = 40f;

	private const float composer_height = 44f;

	private const float composer_bottom_padding = 2f;

	private const float composer_side_padding = 20f;

	[Resolved]
	private SettingsOverlay? nativeSettings { get; set; }

	[Resolved]
	private IRenderer renderer { get; set; }

	public bool IsOpen { get; private set; }

	public SwaetMusicPlayer? MusicPlayer => musicPlayer;

	public bool SettingsOpen { get; private set; }

	public override bool HandlePositionalInput => true;

	public override bool HandleNonPositionalInput => true;

	public override bool AcceptsFocus => true;

	Type ISourceGeneratedHandleInputCache.KnownType => typeof(SwaetSidebar);

	bool ISourceGeneratedHandleInputCache.RequestsPositionalInput => true;

	bool ISourceGeneratedHandleInputCache.RequestsNonPositionalInput => true;

	Type ISourceGeneratedLongRunningLoadCache.KnownType => typeof(SwaetSidebar);

	public event Action<string>? SwaetSaid;

	public SwaetSidebar(SwaetConfig config)
	{
		//IL_001d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0022: Unknown result type (might be due to invalid IL or missing references)
		this.config = config;
		this.RelativeSizeAxes = (Axes)3;
		this.Depth = float.MinValue;
	}

	protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent)
	{
		//IL_0007: Unknown result type (might be due to invalid IL or missing references)
		//IL_000c: Unknown result type (might be due to invalid IL or missing references)
		//IL_000e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0018: Expected Obj, but got Unknown
		//IL_0019: Expected Obj, but got Unknown
		DependencyContainer val = new DependencyContainer(base.CreateChildDependencies(parent));
		val.Cache((object)new OverlayColourProvider((OverlayColourScheme)8));
		return (IReadOnlyDependencyContainer)val;
	}

	public override bool ReceivePositionalInputAt(Vector2 screenSpacePos)
	{
		//IL_002f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0044: Unknown result type (might be due to invalid IL or missing references)
		SwaetMessageMenu swaetMessageMenu = messageMenu;
		if (swaetMessageMenu != null && swaetMessageMenu.IsOpen)
		{
			return true;
		}
		if (IsOpen || SettingsOpen)
		{
			Container val = panel;
			if (val != null && ((Drawable)val).ReceivePositionalInputAt(screenSpacePos))
			{
				return true;
			}
		}
		Container val2 = tab;
		if (val2 != null && ((Drawable)val2).ReceivePositionalInputAt(screenSpacePos))
		{
			return true;
		}
		return false;
	}

	protected override bool ReceivePositionalInputAtSubTree(Vector2 screenSpacePos)
	{
		//IL_0033: Unknown result type (might be due to invalid IL or missing references)
		SwaetMessageMenu swaetMessageMenu = messageMenu;
		if (swaetMessageMenu != null && swaetMessageMenu.IsOpen)
		{
			return true;
		}
		if (IsOpen || SettingsOpen)
		{
			return true;
		}
		Container val = tab;
		if (val == null)
		{
			return false;
		}
		return ((Drawable)val).ReceivePositionalInputAt(screenSpacePos);
	}

	[BackgroundDependencyLoader]
	private void load()
	{
		//IL_0098: Unknown result type (might be due to invalid IL or missing references)
		//IL_009e: Expected Obj, but got Unknown
		//IL_00af: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b5: Expected Obj, but got Unknown
		//IL_00bd: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c3: Expected Obj, but got Unknown
		textures = new SwaetTextures(renderer);
		messageMenu = new SwaetMessageMenu();
		SwaetMusicPlayer swaetMusicPlayer = new SwaetMusicPlayer();
		((Drawable)swaetMusicPlayer).RelativeSizeAxes = (Axes)3;
		musicPlayer = swaetMusicPlayer;
		Drawable[] array = new Drawable[5]
		{
			(Drawable)(inputShield = buildInputShield()),
			(Drawable)(panel = buildPanel()),
			default,
			default,
			default
		};
		SwaetSettingsSidebar swaetSettingsSidebar = new SwaetSettingsSidebar(config, () =>
		{
			CloseSettings();
		}, Close);
		((Drawable)swaetSettingsSidebar).Alpha = 0f;
		array[2] = (Drawable)(settingsSidebar = swaetSettingsSidebar);
		array[3] = (Drawable)(tab = buildTab());
		array[4] = (Drawable)messageMenu;
		this.InternalChildren = array;
		((Drawable)settingsSidebar).Alpha = 0f;
		RefreshConversation();
		musicPlayer.OpenChanged += onMusicOpenChanged;
		portraitOverlay = SwaetPlugin.Instance.PetOverlay;
		if (portraitOverlay != null)
		{
			portraitOverlay.PortraitChanged += applyPortrait;
			applyPortrait(portraitOverlay.CurrentTextureName);
		}
	}

	protected override void LoadComplete()
	{
		//IL_0065: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f0: Unknown result type (might be due to invalid IL or missing references)
		base.LoadComplete();
		if (nativeSettings == null)
		{
			nativeSettings = SwaetPlugin.Instance.SettingsOverlay;
		}
		if (nativeSettings != null)
		{
			((VisibilityContainer)nativeSettings).State.BindValueChanged((Action<ValueChangedEvent<Visibility>>)((ValueChangedEvent<Visibility> v) =>
			{
				//IL_0000: Unknown result type (might be due to invalid IL or missing references)
				//IL_0001: Unknown result type (might be due to invalid IL or missing references)
				//IL_0007: Invalid comparison between Unknown and I4
				if ((int)v.NewValue == 1)
				{
					((Drawable)tab).Hide();
					if (IsOpen || SettingsOpen)
					{
						SwaetLog.Log("原生设置打开 → 立刻收起 swaet 侧边栏（两者不能同时存在）");
						forceClose();
					}
				}
				else if (!fullscreen && !IsOpen)
				{
					((Drawable)tab).Show();
					TransformableExtensions.FadeTo<Container>(tab, 1f, 180.0, (Easing)13);
				}
			}), true);
		}
		IsOpen = false;
		((Drawable)panel).Alpha = 0f;
		((Drawable)panel).Scale = new Vector2(0.985f);
		((Drawable)inputShield).Hide();
		((Drawable)inputShield).Alpha = 0f;
		updateLayout(instant: true);
		updateTab(instant: true);
		((Drawable)settingsSidebar).Hide();
		((Drawable)historyView).Hide();
		((Drawable)quoteBar).Hide();
		((Drawable)messageMenu).Hide();
		if (petSprite != null)
		{
			((Drawable)petSprite).Scale = new Vector2(config.PetFlipHorizontal ? (-1f) : 1f, 1f);
		}
		if (portraitOverlay == null)
		{
			portraitOverlay = SwaetPlugin.Instance.PetOverlay;
			if (portraitOverlay != null)
			{
				portraitOverlay.PortraitChanged += applyPortrait;
				applyPortrait(portraitOverlay.CurrentTextureName);
			}
		}
	}

	protected override void Dispose(bool isDisposing)
	{
		if (isDisposing && portraitOverlay != null)
		{
			portraitOverlay.PortraitChanged -= applyPortrait;
		}
		base.Dispose(isDisposing);
	}

	private Container buildInputShield()
	{
		//IL_0017: Unknown result type (might be due to invalid IL or missing references)
		//IL_001d: Expected Obj, but got Unknown
		InputShield inputShield = new InputShield();
		((Drawable)inputShield).RelativeSizeAxes = (Axes)3;
		((Drawable)inputShield).Alpha = 0f;
		return inputShield;
	}

	private Container buildPanel()
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		//IL_000d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0015: Unknown result type (might be due to invalid IL or missing references)
		//IL_001c: Expected Obj, but got Unknown
		//IL_001c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0023: Unknown result type (might be due to invalid IL or missing references)
		//IL_002e: Expected Obj, but got Unknown
		//IL_002e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0039: Expected Obj, but got Unknown
		//IL_0039: Unknown result type (might be due to invalid IL or missing references)
		//IL_0044: Expected Obj, but got Unknown
		//IL_0044: Unknown result type (might be due to invalid IL or missing references)
		//IL_0045: Unknown result type (might be due to invalid IL or missing references)
		//IL_004a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0054: Expected Obj, but got Unknown
		//IL_0054: Unknown result type (might be due to invalid IL or missing references)
		//IL_0057: Unknown result type (might be due to invalid IL or missing references)
		//IL_0060: Unknown result type (might be due to invalid IL or missing references)
		//IL_0078: Unknown result type (might be due to invalid IL or missing references)
		//IL_007d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0082: Unknown result type (might be due to invalid IL or missing references)
		//IL_0093: Unknown result type (might be due to invalid IL or missing references)
		//IL_0098: Unknown result type (might be due to invalid IL or missing references)
		//IL_009d: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a3: Expected Obj, but got Unknown
		//IL_00a3: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a4: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a9: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b0: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b1: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b6: Unknown result type (might be due to invalid IL or missing references)
		//IL_00bb: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c0: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c5: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d4: Expected Obj, but got Unknown
		//IL_00d4: Expected Obj, but got Unknown
		//IL_00e1: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e3: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ed: Expected Obj, but got Unknown
		//IL_00ed: Expected Obj, but got Unknown
		//IL_00ed: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ee: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f3: Unknown result type (might be due to invalid IL or missing references)
		//IL_00fa: Unknown result type (might be due to invalid IL or missing references)
		//IL_0100: Unknown result type (might be due to invalid IL or missing references)
		//IL_0105: Unknown result type (might be due to invalid IL or missing references)
		//IL_0114: Expected Obj, but got Unknown
		//IL_0114: Expected Obj, but got Unknown
		//IL_0114: Unknown result type (might be due to invalid IL or missing references)
		//IL_0119: Unknown result type (might be due to invalid IL or missing references)
		//IL_0121: Unknown result type (might be due to invalid IL or missing references)
		//IL_0129: Unknown result type (might be due to invalid IL or missing references)
		//IL_012f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0139: Unknown result type (might be due to invalid IL or missing references)
		//IL_0144: Unknown result type (might be due to invalid IL or missing references)
		//IL_014e: Unknown result type (might be due to invalid IL or missing references)
		//IL_015a: Expected Obj, but got Unknown
		//IL_015b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0160: Unknown result type (might be due to invalid IL or missing references)
		//IL_0167: Unknown result type (might be due to invalid IL or missing references)
		//IL_0168: Unknown result type (might be due to invalid IL or missing references)
		//IL_016d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0177: Unknown result type (might be due to invalid IL or missing references)
		//IL_0178: Unknown result type (might be due to invalid IL or missing references)
		//IL_0187: Expected Obj, but got Unknown
		//IL_0187: Unknown result type (might be due to invalid IL or missing references)
		//IL_018e: Expected Obj, but got Unknown
		//IL_019b: Unknown result type (might be due to invalid IL or missing references)
		//IL_019d: Unknown result type (might be due to invalid IL or missing references)
		//IL_01a7: Expected Obj, but got Unknown
		//IL_01a7: Expected Obj, but got Unknown
		//IL_01a7: Unknown result type (might be due to invalid IL or missing references)
		//IL_01a8: Unknown result type (might be due to invalid IL or missing references)
		//IL_01ad: Unknown result type (might be due to invalid IL or missing references)
		//IL_01b4: Unknown result type (might be due to invalid IL or missing references)
		//IL_01bf: Unknown result type (might be due to invalid IL or missing references)
		//IL_01d1: Unknown result type (might be due to invalid IL or missing references)
		//IL_01d6: Unknown result type (might be due to invalid IL or missing references)
		//IL_01e5: Expected Obj, but got Unknown
		//IL_01e5: Expected Obj, but got Unknown
		//IL_01e5: Unknown result type (might be due to invalid IL or missing references)
		//IL_01f7: Unknown result type (might be due to invalid IL or missing references)
		//IL_0201: Expected Obj, but got Unknown
		//IL_0201: Expected Obj, but got Unknown
		//IL_0201: Unknown result type (might be due to invalid IL or missing references)
		//IL_0213: Unknown result type (might be due to invalid IL or missing references)
		//IL_021d: Expected Obj, but got Unknown
		//IL_021d: Expected Obj, but got Unknown
		//IL_021d: Unknown result type (might be due to invalid IL or missing references)
		//IL_022f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0239: Expected Obj, but got Unknown
		//IL_0239: Expected Obj, but got Unknown
		//IL_0239: Unknown result type (might be due to invalid IL or missing references)
		//IL_024b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0255: Expected Obj, but got Unknown
		//IL_0255: Expected Obj, but got Unknown
		//IL_0255: Unknown result type (might be due to invalid IL or missing references)
		//IL_0267: Unknown result type (might be due to invalid IL or missing references)
		//IL_0271: Expected Obj, but got Unknown
		//IL_0271: Expected Obj, but got Unknown
		//IL_0271: Unknown result type (might be due to invalid IL or missing references)
		//IL_0283: Unknown result type (might be due to invalid IL or missing references)
		//IL_028d: Expected Obj, but got Unknown
		//IL_028d: Expected Obj, but got Unknown
		//IL_028d: Unknown result type (might be due to invalid IL or missing references)
		//IL_029f: Unknown result type (might be due to invalid IL or missing references)
		//IL_02a9: Expected Obj, but got Unknown
		//IL_02a9: Expected Obj, but got Unknown
		//IL_02a9: Unknown result type (might be due to invalid IL or missing references)
		//IL_02b0: Unknown result type (might be due to invalid IL or missing references)
		//IL_02ba: Expected Obj, but got Unknown
		//IL_02ba: Expected Obj, but got Unknown
		//IL_02bb: Expected Obj, but got Unknown
		Container val = new Container
		{
			Anchor = (Anchor)9,
			Origin = (Anchor)9
		};
		((Container<Drawable>)val).Masking = true;
		((Drawable)val).AlwaysPresent = true;
		((Container<Drawable>)val).CornerRadius = 12f;
		((Container<Drawable>)val).CornerExponent = 2.2f;
		((Container<Drawable>)val).BorderThickness = 1f;
		((Container<Drawable>)val).BorderColour = (ColourInfo)(SwaetTheme.Border);
		((Container<Drawable>)val).EdgeEffect = new EdgeEffectParameters
		{
			Type = (EdgeEffectType)2,
			Radius = 18f,
			Colour = (SRGBColour)(new Color4((byte)0, (byte)0, (byte)0, (byte)120)),
			Offset = new Vector2(0f, 0f)
		};
		((Container<Drawable>)val).Add((Drawable)new Box
		{
			RelativeSizeAxes = (Axes)3,
			Colour = ColourInfo.GradientVertical((SRGBColour)(SwaetTheme.PanelTop), (SRGBColour)(SwaetTheme.PanelBottom))
		});
		PanelBlocker panelBlocker = new PanelBlocker();
		((Drawable)panelBlocker).RelativeSizeAxes = (Axes)3;
		((Container<Drawable>)val).Add((Drawable)panelBlocker);
		((Container<Drawable>)val).Add((Drawable)new Box
		{
			RelativeSizeAxes = (Axes)3,
			Colour = (ColourInfo)(new Color4((byte)8, (byte)4, (byte)8, (byte)44))
		});
		Container val2 = new Container
		{
			Anchor = (Anchor)33,
			Origin = (Anchor)18,
			Size = new Vector2(360f),
			Position = new Vector2(50f, -30f),
			Alpha = 0.1f
		};
		((Container<Drawable>)(object)val2).Child = (Drawable)new Circle
		{
			RelativeSizeAxes = (Axes)3,
			Colour = (ColourInfo)(SwaetTheme.Pink),
			Blending = BlendingParameters.Additive
		};
		((Container<Drawable>)val).Add((Drawable)(object)val2);
		SwaetTriangleField swaetTriangleField = new SwaetTriangleField();
		((Drawable)swaetTriangleField).RelativeSizeAxes = (Axes)3;
		((Container<Drawable>)val).Add((Drawable)swaetTriangleField);
		((Container<Drawable>)val).Add((Drawable)new Box
		{
			RelativeSizeAxes = (Axes)1,
			Height = 1f,
			Colour = (ColourInfo)(new Color4(byte.MaxValue, (byte)195, (byte)224, (byte)70))
		});
		((Container<Drawable>)val).Add((Drawable)(header = buildHeader()));
		((Container<Drawable>)val).Add((Drawable)(hero = buildHero()));
		((Container<Drawable>)val).Add((Drawable)(body = buildBody()));
		((Container<Drawable>)val).Add((Drawable)(composer = buildComposer()));
		((Container<Drawable>)val).Add((Drawable)(quoteBar = buildQuoteBar()));
		((Container<Drawable>)val).Add((Drawable)(footer = buildFooter()));
		((Container<Drawable>)val).Add((Drawable)(musicHost = buildMusicHost()));
		((Container<Drawable>)val).Add((Drawable)avatar);
		return val;
	}

	private Container buildMusicHost()
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		//IL_000e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0020: Unknown result type (might be due to invalid IL or missing references)
		//IL_0021: Unknown result type (might be due to invalid IL or missing references)
		//IL_0027: Expected Obj, but got Unknown
		//IL_0027: Unknown result type (might be due to invalid IL or missing references)
		//IL_002e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0038: Expected Obj, but got Unknown
		//IL_0038: Expected Obj, but got Unknown
		//IL_0039: Expected Obj, but got Unknown
		Container val = new Container
		{
			RelativeSizeAxes = (Axes)1
		};
		MarginPadding padding = default;
		padding.Horizontal = 14f;
		((Container<Drawable>)val).Padding = padding;
		((Container<Drawable>)val).Add((Drawable)musicPlayer);
		return val;
	}

	private Container buildHeader()
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		//IL_000c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0018: Expected Obj, but got Unknown
		//IL_002c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0036: Expected Obj, but got Unknown
		//IL_0036: Unknown result type (might be due to invalid IL or missing references)
		//IL_003b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0043: Unknown result type (might be due to invalid IL or missing references)
		//IL_004b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0056: Unknown result type (might be due to invalid IL or missing references)
		//IL_0061: Expected Obj, but got Unknown
		//IL_007a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0092: Unknown result type (might be due to invalid IL or missing references)
		//IL_0099: Expected Obj, but got Unknown
		//IL_00a0: Unknown result type (might be due to invalid IL or missing references)
		//IL_00cb: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d0: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d6: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e0: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e1: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e6: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f0: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f8: Unknown result type (might be due to invalid IL or missing references)
		//IL_0100: Unknown result type (might be due to invalid IL or missing references)
		//IL_010b: Unknown result type (might be due to invalid IL or missing references)
		//IL_010c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0117: Expected Obj, but got Unknown
		//IL_0119: Unknown result type (might be due to invalid IL or missing references)
		//IL_011e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0124: Unknown result type (might be due to invalid IL or missing references)
		//IL_012e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0143: Unknown result type (might be due to invalid IL or missing references)
		//IL_0148: Unknown result type (might be due to invalid IL or missing references)
		//IL_0152: Unknown result type (might be due to invalid IL or missing references)
		//IL_015a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0163: Expected Obj, but got Unknown
		//IL_0170: Unknown result type (might be due to invalid IL or missing references)
		//IL_017a: Expected Obj, but got Unknown
		//IL_017a: Unknown result type (might be due to invalid IL or missing references)
		//IL_017f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0186: Expected Obj, but got Unknown
		//IL_0186: Unknown result type (might be due to invalid IL or missing references)
		//IL_018d: Expected Obj, but got Unknown
		//IL_018d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0198: Unknown result type (might be due to invalid IL or missing references)
		//IL_01a2: Expected Obj, but got Unknown
		//IL_01a2: Unknown result type (might be due to invalid IL or missing references)
		//IL_01aa: Unknown result type (might be due to invalid IL or missing references)
		//IL_01b4: Expected Obj, but got Unknown
		//IL_01bb: Unknown result type (might be due to invalid IL or missing references)
		//IL_01c0: Unknown result type (might be due to invalid IL or missing references)
		//IL_01c6: Unknown result type (might be due to invalid IL or missing references)
		//IL_01d0: Unknown result type (might be due to invalid IL or missing references)
		//IL_01db: Unknown result type (might be due to invalid IL or missing references)
		//IL_01e5: Unknown result type (might be due to invalid IL or missing references)
		//IL_01e6: Unknown result type (might be due to invalid IL or missing references)
		//IL_01eb: Unknown result type (might be due to invalid IL or missing references)
		//IL_01fa: Expected Obj, but got Unknown
		//IL_020b: Unknown result type (might be due to invalid IL or missing references)
		//IL_021f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0229: Expected Obj, but got Unknown
		//IL_0236: Unknown result type (might be due to invalid IL or missing references)
		//IL_0240: Expected Obj, but got Unknown
		//IL_024c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0256: Expected Obj, but got Unknown
		//IL_0256: Unknown result type (might be due to invalid IL or missing references)
		//IL_025b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0263: Unknown result type (might be due to invalid IL or missing references)
		//IL_026b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0276: Unknown result type (might be due to invalid IL or missing references)
		//IL_0282: Expected Obj, but got Unknown
		//IL_029e: Unknown result type (might be due to invalid IL or missing references)
		//IL_02de: Unknown result type (might be due to invalid IL or missing references)
		//IL_02e8: Expected Obj, but got Unknown
		//IL_032b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0335: Expected Obj, but got Unknown
		//IL_0341: Unknown result type (might be due to invalid IL or missing references)
		//IL_034b: Expected Obj, but got Unknown
		//IL_0376: Unknown result type (might be due to invalid IL or missing references)
		//IL_03b7: Unknown result type (might be due to invalid IL or missing references)
		//IL_03c1: Expected Obj, but got Unknown
		//IL_03c1: Unknown result type (might be due to invalid IL or missing references)
		//IL_03fc: Unknown result type (might be due to invalid IL or missing references)
		//IL_041a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0424: Expected Obj, but got Unknown
		//IL_0424: Unknown result type (might be due to invalid IL or missing references)
		//IL_045f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0471: Unknown result type (might be due to invalid IL or missing references)
		//IL_047b: Expected Obj, but got Unknown
		//IL_0481: Unknown result type (might be due to invalid IL or missing references)
		//IL_0486: Unknown result type (might be due to invalid IL or missing references)
		//IL_048e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0496: Unknown result type (might be due to invalid IL or missing references)
		//IL_049d: Unknown result type (might be due to invalid IL or missing references)
		//IL_04a8: Unknown result type (might be due to invalid IL or missing references)
		//IL_04a9: Unknown result type (might be due to invalid IL or missing references)
		//IL_04ae: Unknown result type (might be due to invalid IL or missing references)
		//IL_04bd: Expected Obj, but got Unknown
		Container val = new Container
		{
			RelativeSizeAxes = (Axes)1,
			Height = 56f
		};
		PanelBlocker panelBlocker = new PanelBlocker();
		((Drawable)panelBlocker).RelativeSizeAxes = (Axes)3;
		((Container<Drawable>)(object)val).Add((Drawable)panelBlocker);
		FillFlowContainer val2 = new FillFlowContainer
		{
			Anchor = (Anchor)10,
			Origin = (Anchor)10,
			Position = new Vector2(20f, 0f)
		};
		((Container<Drawable>)(object)val2).AutoSizeAxes = (Axes)3;
		((FillFlowContainer<Drawable>)(object)val2).Direction = (FillDirection)1;
		((FillFlowContainer<Drawable>)(object)val2).Spacing = new Vector2(9f, 0f);
		brandFlow = val2;
		FillFlowContainer val3 = brandFlow;
		Container val4 = new Container();
		((Drawable)val4).Size = new Vector2(22f);
		((Drawable)val4).Anchor = (Anchor)10;
		((Drawable)val4).Origin = (Anchor)10;
		((Container<Drawable>)(object)val4).Children = new Drawable[2]
		{
			(Drawable)new osu.Framework.Graphics.Shapes.Triangle
			{
				Size = new Vector2(16f),
				Colour = (ColourInfo)(SwaetTheme.Pink),
				Anchor = (Anchor)18,
				Origin = (Anchor)18,
				Rotation = -18f,
				Blending = BlendingParameters.Additive
			},
			(Drawable)new Circle
			{
				Size = new Vector2(6f),
				Colour = (ColourInfo)(new Color4(byte.MaxValue, (byte)240, (byte)247, (byte)230)),
				Anchor = (Anchor)18,
				Origin = (Anchor)18
			}
		};
		((Container<Drawable>)(object)val3).Add((Drawable)val4);
		FillFlowContainer val5 = new FillFlowContainer();
		((Container<Drawable>)val5).AutoSizeAxes = (Axes)3;
		((FillFlowContainer<Drawable>)val5).Direction = (FillDirection)2;
		((FillFlowContainer<Drawable>)val5).Spacing = new Vector2(0f, -2f);
		((Drawable)val5).Anchor = (Anchor)10;
		((Drawable)val5).Origin = (Anchor)10;
		FillFlowContainer val6 = val5;
		((Container<Drawable>)(object)val6).Add((Drawable)new OsuSpriteText
		{
			Text = (LocalisableString)("SWAET"),
			Font = SwaetTheme.Display(18f, (FontWeight)700),
			Colour = (ColourInfo)(SwaetTheme.Text)
		});
		((Container<Drawable>)(object)val6).Add((Drawable)SwaetTheme.Latin("DESKTOP COMPANION", 7.5f, SwaetTheme.TextFaint, (FontWeight)600));
		((Container<Drawable>)(object)brandFlow).Add((Drawable)val6);
		((Container<Drawable>)(object)val).Add((Drawable)brandFlow);
		FillFlowContainer val7 = new FillFlowContainer
		{
			Anchor = (Anchor)10,
			Origin = (Anchor)10,
			Position = new Vector2(150f, 0f)
		};
		((Container<Drawable>)(object)val7).AutoSizeAxes = (Axes)3;
		((FillFlowContainer<Drawable>)(object)val7).Direction = (FillDirection)1;
		((FillFlowContainer<Drawable>)(object)val7).Spacing = new Vector2(8f, 0f);
		metaFlow = val7;
		((Container<Drawable>)(object)metaFlow).Add((Drawable)new SwaetPill("v0.7.1"));
		SwaetDiscButton swaetDiscButton = new SwaetDiscButton(ToggleMusic);
		((Drawable)swaetDiscButton).Anchor = (Anchor)10;
		((Drawable)swaetDiscButton).Origin = (Anchor)10;
		musicDisc = swaetDiscButton;
		((Container<Drawable>)(object)metaFlow).Add((Drawable)musicDisc);
		((Container<Drawable>)(object)val).Add((Drawable)metaFlow);
		SwaetMusicBar swaetMusicBar = new SwaetMusicBar(musicPlayer);
		((Drawable)swaetMusicBar).Anchor = (Anchor)10;
		((Drawable)swaetMusicBar).Origin = (Anchor)10;
		((Drawable)swaetMusicBar).Position = new Vector2(262f, 0f);
		((Drawable)swaetMusicBar).Height = 36f;
		musicBar = swaetMusicBar;
		musicBar.ContextRequested = (Vector2 position) =>
		{
			//IL_0006: Unknown result type (might be due to invalid IL or missing references)
			musicPlayer.ShowCurrentContextMenu(position);
		};
		((Container<Drawable>)(object)val).Add((Drawable)musicBar);
		SwaetIconButton swaetIconButton = new SwaetIconButton(OsuIcon.ExpandA, ToggleFullscreen, 28f);
		((Drawable)swaetIconButton).Anchor = (Anchor)34;
		((Drawable)swaetIconButton).Origin = (Anchor)34;
		((Drawable)swaetIconButton).Position = new Vector2(-52f, 0f);
		fullscreenButton = swaetIconButton;
		((Container<Drawable>)(object)val).Add((Drawable)fullscreenButton);
		SwaetIconButton swaetIconButton2 = new SwaetIconButton(OsuIcon.Cross, Close, 28f);
		((Drawable)swaetIconButton2).Anchor = (Anchor)34;
		((Drawable)swaetIconButton2).Origin = (Anchor)34;
		((Drawable)swaetIconButton2).Position = new Vector2(-16f, 0f);
		((Container<Drawable>)(object)val).Add((Drawable)swaetIconButton2);
		((Container<Drawable>)(object)val).Add((Drawable)new Box
		{
			Anchor = (Anchor)20,
			Origin = (Anchor)20,
			RelativeSizeAxes = (Axes)1,
			Height = 1f,
			Colour = (ColourInfo)(SwaetTheme.Divider)
		});
		return val;
	}

	private Container buildHero()
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		//IL_000c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0017: Unknown result type (might be due to invalid IL or missing references)
		//IL_001c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0024: Unknown result type (might be due to invalid IL or missing references)
		//IL_002c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0032: Unknown result type (might be due to invalid IL or missing references)
		//IL_003c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0047: Unknown result type (might be due to invalid IL or missing references)
		//IL_0051: Unknown result type (might be due to invalid IL or missing references)
		//IL_005d: Expected Obj, but got Unknown
		//IL_005d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0062: Unknown result type (might be due to invalid IL or missing references)
		//IL_006a: Expected Obj, but got Unknown
		//IL_0099: Unknown result type (might be due to invalid IL or missing references)
		//IL_009e: Unknown result type (might be due to invalid IL or missing references)
		//IL_00af: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b6: Expected Obj, but got Unknown
		//IL_00b6: Unknown result type (might be due to invalid IL or missing references)
		//IL_00bb: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c3: Unknown result type (might be due to invalid IL or missing references)
		//IL_00cb: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d1: Unknown result type (might be due to invalid IL or missing references)
		//IL_00db: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e6: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f0: Unknown result type (might be due to invalid IL or missing references)
		//IL_00fc: Expected Obj, but got Unknown
		//IL_00fd: Unknown result type (might be due to invalid IL or missing references)
		//IL_0102: Unknown result type (might be due to invalid IL or missing references)
		//IL_0109: Unknown result type (might be due to invalid IL or missing references)
		//IL_010a: Unknown result type (might be due to invalid IL or missing references)
		//IL_010f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0119: Unknown result type (might be due to invalid IL or missing references)
		//IL_011a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0129: Expected Obj, but got Unknown
		//IL_0129: Unknown result type (might be due to invalid IL or missing references)
		//IL_0130: Expected Obj, but got Unknown
		//IL_0131: Unknown result type (might be due to invalid IL or missing references)
		//IL_0136: Unknown result type (might be due to invalid IL or missing references)
		//IL_013e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0146: Unknown result type (might be due to invalid IL or missing references)
		//IL_0151: Unknown result type (might be due to invalid IL or missing references)
		//IL_015b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0161: Unknown result type (might be due to invalid IL or missing references)
		//IL_016b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0172: Expected Obj, but got Unknown
		//IL_0172: Unknown result type (might be due to invalid IL or missing references)
		//IL_017d: Expected Obj, but got Unknown
		//IL_0182: Expected Obj, but got Unknown
		//IL_018d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0192: Unknown result type (might be due to invalid IL or missing references)
		//IL_0199: Unknown result type (might be due to invalid IL or missing references)
		//IL_01ab: Unknown result type (might be due to invalid IL or missing references)
		//IL_01b0: Unknown result type (might be due to invalid IL or missing references)
		//IL_01bf: Expected Obj, but got Unknown
		//IL_01c0: Unknown result type (might be due to invalid IL or missing references)
		//IL_01c5: Unknown result type (might be due to invalid IL or missing references)
		//IL_01db: Unknown result type (might be due to invalid IL or missing references)
		//IL_01e3: Unknown result type (might be due to invalid IL or missing references)
		//IL_01eb: Unknown result type (might be due to invalid IL or missing references)
		//IL_01f7: Expected Obj, but got Unknown
		//IL_0208: Unknown result type (might be due to invalid IL or missing references)
		//IL_0212: Expected Obj, but got Unknown
		//IL_021d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0281: Unknown result type (might be due to invalid IL or missing references)
		//IL_028b: Expected Obj, but got Unknown
		//IL_028b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0290: Unknown result type (might be due to invalid IL or missing references)
		//IL_0298: Unknown result type (might be due to invalid IL or missing references)
		//IL_02a0: Unknown result type (might be due to invalid IL or missing references)
		//IL_02ab: Unknown result type (might be due to invalid IL or missing references)
		//IL_02b5: Unknown result type (might be due to invalid IL or missing references)
		//IL_02c0: Unknown result type (might be due to invalid IL or missing references)
		//IL_02c7: Expected Obj, but got Unknown
		//IL_02c7: Unknown result type (might be due to invalid IL or missing references)
		//IL_02ce: Expected Obj, but got Unknown
		//IL_02ce: Unknown result type (might be due to invalid IL or missing references)
		//IL_02d9: Unknown result type (might be due to invalid IL or missing references)
		//IL_02e3: Expected Obj, but got Unknown
		//IL_02e4: Expected Obj, but got Unknown
		//IL_02ef: Unknown result type (might be due to invalid IL or missing references)
		//IL_0314: Unknown result type (might be due to invalid IL or missing references)
		//IL_031e: Expected Obj, but got Unknown
		//IL_0329: Unknown result type (might be due to invalid IL or missing references)
		//IL_034e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0358: Expected Obj, but got Unknown
		//IL_0358: Unknown result type (might be due to invalid IL or missing references)
		//IL_035d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0364: Expected Obj, but got Unknown
		//IL_0364: Unknown result type (might be due to invalid IL or missing references)
		//IL_036b: Expected Obj, but got Unknown
		//IL_036b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0376: Unknown result type (might be due to invalid IL or missing references)
		//IL_0380: Expected Obj, but got Unknown
		//IL_0380: Unknown result type (might be due to invalid IL or missing references)
		//IL_0383: Unknown result type (might be due to invalid IL or missing references)
		//IL_0395: Unknown result type (might be due to invalid IL or missing references)
		//IL_039e: Expected Obj, but got Unknown
		//IL_03b2: Unknown result type (might be due to invalid IL or missing references)
		//IL_03d5: Unknown result type (might be due to invalid IL or missing references)
		//IL_03f6: Unknown result type (might be due to invalid IL or missing references)
		//IL_0400: Expected Obj, but got Unknown
		//IL_040c: Unknown result type (might be due to invalid IL or missing references)
		//IL_042a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0434: Expected Obj, but got Unknown
		//IL_043c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0446: Expected Obj, but got Unknown
		//IL_0446: Unknown result type (might be due to invalid IL or missing references)
		//IL_0448: Unknown result type (might be due to invalid IL or missing references)
		//IL_0452: Expected Obj, but got Unknown
		//IL_0452: Expected Obj, but got Unknown
		//IL_045d: Unknown result type (might be due to invalid IL or missing references)
		//IL_04a0: Unknown result type (might be due to invalid IL or missing references)
		//IL_04aa: Unknown result type (might be due to invalid IL or missing references)
		//IL_04b1: Unknown result type (might be due to invalid IL or missing references)
		//IL_04bb: Expected Obj, but got Unknown
		//IL_04bb: Expected Obj, but got Unknown
		//IL_04bb: Unknown result type (might be due to invalid IL or missing references)
		//IL_04c0: Unknown result type (might be due to invalid IL or missing references)
		//IL_04c8: Unknown result type (might be due to invalid IL or missing references)
		//IL_04d0: Unknown result type (might be due to invalid IL or missing references)
		//IL_04db: Unknown result type (might be due to invalid IL or missing references)
		//IL_04e5: Unknown result type (might be due to invalid IL or missing references)
		//IL_04f0: Unknown result type (might be due to invalid IL or missing references)
		//IL_04fa: Unknown result type (might be due to invalid IL or missing references)
		//IL_0501: Expected Obj, but got Unknown
		//IL_0501: Unknown result type (might be due to invalid IL or missing references)
		//IL_050c: Expected Obj, but got Unknown
		//IL_050e: Expected Obj, but got Unknown
		//IL_0515: Unknown result type (might be due to invalid IL or missing references)
		//IL_051a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0521: Unknown result type (might be due to invalid IL or missing references)
		//IL_0533: Unknown result type (might be due to invalid IL or missing references)
		//IL_0538: Unknown result type (might be due to invalid IL or missing references)
		//IL_0547: Expected Obj, but got Unknown
		//IL_0548: Unknown result type (might be due to invalid IL or missing references)
		//IL_054d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0554: Unknown result type (might be due to invalid IL or missing references)
		//IL_055f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0560: Unknown result type (might be due to invalid IL or missing references)
		//IL_0565: Unknown result type (might be due to invalid IL or missing references)
		//IL_0574: Expected Obj, but got Unknown
		//IL_0581: Unknown result type (might be due to invalid IL or missing references)
		//IL_058b: Expected Obj, but got Unknown
		//IL_058b: Unknown result type (might be due to invalid IL or missing references)
		//IL_058e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0598: Expected Obj, but got Unknown
		//IL_0598: Expected Obj, but got Unknown
		//IL_05a3: Unknown result type (might be due to invalid IL or missing references)
		//IL_05e6: Unknown result type (might be due to invalid IL or missing references)
		//IL_0600: Unknown result type (might be due to invalid IL or missing references)
		//IL_0607: Unknown result type (might be due to invalid IL or missing references)
		//IL_0611: Expected Obj, but got Unknown
		//IL_0611: Expected Obj, but got Unknown
		//IL_0611: Unknown result type (might be due to invalid IL or missing references)
		//IL_0612: Unknown result type (might be due to invalid IL or missing references)
		//IL_0617: Unknown result type (might be due to invalid IL or missing references)
		//IL_061f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0627: Unknown result type (might be due to invalid IL or missing references)
		//IL_062e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0639: Unknown result type (might be due to invalid IL or missing references)
		//IL_063a: Unknown result type (might be due to invalid IL or missing references)
		//IL_063f: Unknown result type (might be due to invalid IL or missing references)
		//IL_064e: Expected Obj, but got Unknown
		//IL_064e: Expected Obj, but got Unknown
		//IL_064f: Expected Obj, but got Unknown
		Container val = new Container
		{
			RelativeSizeAxes = (Axes)1,
			Height = 148f
		};
		Container val2 = new Container
		{
			Anchor = (Anchor)33,
			Origin = (Anchor)18,
			Size = new Vector2(164f),
			Position = new Vector2(-56f, 80f),
			Alpha = 0f
		};
		Container val3 = new Container
		{
			RelativeSizeAxes = (Axes)3
		};
		((Container<Drawable>)(object)val3).Masking = true;
		((Container<Drawable>)(object)val3).CornerRadius = 86f;
		((Container<Drawable>)(object)val3).BorderThickness = 1f;
		((Container<Drawable>)(object)val3).BorderColour = (ColourInfo)(new Color4(byte.MaxValue, (byte)144, (byte)194, (byte)40));
		((Container<Drawable>)(object)val2).Child = (Drawable)(object)val3;
		((Container<Drawable>)val).Add((Drawable)(object)val2);
		Container val4 = new Container
		{
			Anchor = (Anchor)33,
			Origin = (Anchor)18,
			Size = new Vector2(190f),
			Position = new Vector2(-54f, 84f),
			Alpha = 0f
		};
		((Container<Drawable>)(object)val4).Child = (Drawable)new Circle
		{
			RelativeSizeAxes = (Axes)3,
			Colour = (ColourInfo)(SwaetTheme.Pink),
			Blending = BlendingParameters.Additive
		};
		((Container<Drawable>)val).Add((Drawable)(object)val4);
		Container val5 = new Container
		{
			Anchor = (Anchor)33,
			Origin = (Anchor)18,
			Position = new Vector2(-64f, 80f),
			Size = new Vector2(156f)
		};
		((Container<Drawable>)val5).Masking = true;
		((Container<Drawable>)val5).CornerRadius = 16f;
		avatar = val5;
		((Container<Drawable>)(object)avatar).Add((Drawable)new Box
		{
			RelativeSizeAxes = (Axes)3,
			Colour = (ColourInfo)(new Color4(byte.MaxValue, (byte)245, (byte)250, (byte)12))
		});
		petSprite = new Sprite
		{
			Texture = textures.Get("plstand"),
			Anchor = (Anchor)18,
			Origin = (Anchor)18,
			FillMode = (FillMode)2
		};
		((Container<Drawable>)(object)avatar).Add((Drawable)petSprite);
		avatarHint = SwaetTheme.Label("摸摸她", 9f, SwaetTheme.TextFaint, (FontWeight)400);
		((Drawable)avatarHint).Anchor = (Anchor)20;
		((Drawable)avatarHint).Origin = (Anchor)20;
		((Drawable)avatarHint).Y = -4f;
		((Drawable)avatarHint).Alpha = 0f;
		((Container<Drawable>)(object)avatar).Add((Drawable)avatarHint);
		FillFlowContainer val6 = new FillFlowContainer
		{
			Anchor = (Anchor)9,
			Origin = (Anchor)9,
			Position = new Vector2(20f, 20f),
			Width = 250f
		};
		((Container<Drawable>)val6).AutoSizeAxes = (Axes)2;
		((FillFlowContainer<Drawable>)val6).Direction = (FillDirection)2;
		((FillFlowContainer<Drawable>)val6).Spacing = new Vector2(0f, 4f);
		FillFlowContainer val7 = val6;
		greeting = SwaetTheme.Label("晚上好，主人", 23f, SwaetTheme.Text, (FontWeight)600);
		((Container<Drawable>)(object)val7).Add((Drawable)greeting);
		statusLine = SwaetTheme.Label("我在。想说什么都可以。", 12f, SwaetTheme.TextMuted, (FontWeight)400);
		((Container<Drawable>)(object)val7).Add((Drawable)statusLine);
		FillFlowContainer val8 = new FillFlowContainer();
		((Container<Drawable>)val8).AutoSizeAxes = (Axes)3;
		((FillFlowContainer<Drawable>)val8).Direction = (FillDirection)1;
		((FillFlowContainer<Drawable>)val8).Spacing = new Vector2(6f, 0f);
		((Drawable)val8).Margin = new MarginPadding
		{
			Top = 8f
		};
		FillFlowContainer val9 = val8;
		onlinePill = new SwaetPill("ONLINE", new Color4((byte)120, byte.MaxValue, (byte)190, (byte)22), 9f, new Color4((byte)150, byte.MaxValue, (byte)196, byte.MaxValue));
		((Container<Drawable>)(object)val9).Add((Drawable)onlinePill);
		moodPill = new SwaetPill("♡ " + SwaetMood.Label(), SwaetTheme.PinkGhost);
		((Container<Drawable>)(object)val9).Add((Drawable)moodPill);
		((Container<Drawable>)(object)val7).Add((Drawable)val9);
		((Container<Drawable>)val).Add((Drawable)val7);
		favorText = SwaetTheme.Label("", 10.5f, SwaetTheme.TextMuted, (FontWeight)500);
		((Drawable)favorText).Anchor = (Anchor)9;
		((Drawable)favorText).Origin = (Anchor)9;
		((Drawable)favorText).Position = new Vector2(21f, 110f);
		((Container<Drawable>)val).Add((Drawable)favorText);
		Container val10 = new Container
		{
			Anchor = (Anchor)9,
			Origin = (Anchor)9,
			Position = new Vector2(21f, 128f),
			Size = new Vector2(166f, 3f)
		};
		((Container<Drawable>)val10).Masking = true;
		((Container<Drawable>)val10).CornerRadius = 2f;
		Container val11 = val10;
		((Container<Drawable>)(object)val11).Add((Drawable)new Box
		{
			RelativeSizeAxes = (Axes)3,
			Colour = (ColourInfo)(new Color4(byte.MaxValue, (byte)240, (byte)247, (byte)26))
		});
		favorFill = new Box
		{
			RelativeSizeAxes = (Axes)3,
			Width = 0f,
			Colour = (ColourInfo)(SwaetTheme.Pink)
		};
		((Container<Drawable>)(object)val11).Add((Drawable)favorFill);
		((Container<Drawable>)val).Add((Drawable)val11);
		thinkingText = SwaetTheme.Label("她正在想…", 10.5f, SwaetTheme.PinkSoft, (FontWeight)600);
		((Drawable)thinkingText).Anchor = (Anchor)9;
		((Drawable)thinkingText).Origin = (Anchor)9;
		((Drawable)thinkingText).Position = new Vector2(106f, 110f);
		((Drawable)thinkingText).Alpha = 0f;
		((Container<Drawable>)val).Add((Drawable)thinkingText);
		((Container<Drawable>)val).Add((Drawable)new Box
		{
			Anchor = (Anchor)20,
			Origin = (Anchor)20,
			RelativeSizeAxes = (Axes)1,
			Height = 1f,
			Colour = (ColourInfo)(SwaetTheme.Divider)
		});
		return val;
	}

	private Container buildBody()
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		//IL_000c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0013: Expected Obj, but got Unknown
		//IL_0014: Expected Obj, but got Unknown
		//IL_0014: Unknown result type (might be due to invalid IL or missing references)
		//IL_0019: Unknown result type (might be due to invalid IL or missing references)
		//IL_0020: Unknown result type (might be due to invalid IL or missing references)
		//IL_0027: Expected Obj, but got Unknown
		//IL_0027: Unknown result type (might be due to invalid IL or missing references)
		//IL_0032: Expected Obj, but got Unknown
		//IL_0033: Expected Obj, but got Unknown
		//IL_0039: Unknown result type (might be due to invalid IL or missing references)
		//IL_003e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0045: Unknown result type (might be due to invalid IL or missing references)
		//IL_004c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0051: Unknown result type (might be due to invalid IL or missing references)
		//IL_0060: Expected Obj, but got Unknown
		//IL_0067: Unknown result type (might be due to invalid IL or missing references)
		//IL_0071: Expected Obj, but got Unknown
		//IL_0098: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a2: Expected Obj, but got Unknown
		//IL_00a2: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a7: Unknown result type (might be due to invalid IL or missing references)
		//IL_00af: Expected Obj, but got Unknown
		//IL_00c8: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d4: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f3: Unknown result type (might be due to invalid IL or missing references)
		//IL_0112: Unknown result type (might be due to invalid IL or missing references)
		//IL_011c: Expected Obj, but got Unknown
		//IL_0128: Unknown result type (might be due to invalid IL or missing references)
		//IL_0132: Expected Obj, but got Unknown
		//IL_0132: Unknown result type (might be due to invalid IL or missing references)
		//IL_0139: Expected Obj, but got Unknown
		//IL_017f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0184: Unknown result type (might be due to invalid IL or missing references)
		//IL_0185: Unknown result type (might be due to invalid IL or missing references)
		//IL_018f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0195: Unknown result type (might be due to invalid IL or missing references)
		//IL_019f: Unknown result type (might be due to invalid IL or missing references)
		//IL_01a7: Unknown result type (might be due to invalid IL or missing references)
		//IL_01af: Unknown result type (might be due to invalid IL or missing references)
		//IL_01c1: Unknown result type (might be due to invalid IL or missing references)
		//IL_01c6: Unknown result type (might be due to invalid IL or missing references)
		//IL_01d1: Expected Obj, but got Unknown
		//IL_01d3: Unknown result type (might be due to invalid IL or missing references)
		//IL_01d8: Unknown result type (might be due to invalid IL or missing references)
		//IL_01de: Unknown result type (might be due to invalid IL or missing references)
		//IL_01e8: Unknown result type (might be due to invalid IL or missing references)
		//IL_01f3: Unknown result type (might be due to invalid IL or missing references)
		//IL_01fd: Unknown result type (might be due to invalid IL or missing references)
		//IL_01fe: Unknown result type (might be due to invalid IL or missing references)
		//IL_0203: Unknown result type (might be due to invalid IL or missing references)
		//IL_020d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0215: Unknown result type (might be due to invalid IL or missing references)
		//IL_021d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0229: Expected Obj, but got Unknown
		//IL_0242: Unknown result type (might be due to invalid IL or missing references)
		//IL_024c: Expected Obj, but got Unknown
		//IL_024d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0252: Unknown result type (might be due to invalid IL or missing references)
		//IL_0259: Unknown result type (might be due to invalid IL or missing references)
		//IL_0269: Expected Obj, but got Unknown
		//IL_0295: Unknown result type (might be due to invalid IL or missing references)
		//IL_029f: Expected Obj, but got Unknown
		//IL_029f: Unknown result type (might be due to invalid IL or missing references)
		//IL_02a4: Unknown result type (might be due to invalid IL or missing references)
		//IL_02ad: Expected Obj, but got Unknown
		//IL_02c9: Unknown result type (might be due to invalid IL or missing references)
		//IL_02d5: Unknown result type (might be due to invalid IL or missing references)
		//IL_02f5: Unknown result type (might be due to invalid IL or missing references)
		//IL_0315: Unknown result type (might be due to invalid IL or missing references)
		//IL_031f: Expected Obj, but got Unknown
		//IL_0330: Unknown result type (might be due to invalid IL or missing references)
		//IL_033a: Expected Obj, but got Unknown
		//IL_0346: Unknown result type (might be due to invalid IL or missing references)
		//IL_0350: Expected Obj, but got Unknown
		Container val = new Container
		{
			RelativeSizeAxes = (Axes)1
		};
		((Container<Drawable>)val).Masking = true;
		Container val2 = val;
		Container val3 = new Container
		{
			RelativeSizeAxes = (Axes)3
		};
		((Container<Drawable>)val3).Masking = true;
		((Container<Drawable>)val3).CornerRadius = 10f;
		Container val4 = val3;
		((Container<Drawable>)(object)val4).Add((Drawable)new Box
		{
			RelativeSizeAxes = (Axes)3,
			Colour = (ColourInfo)(new Color4((byte)8, (byte)4, (byte)9, (byte)64))
		});
		((Container<Drawable>)(object)val2).Add((Drawable)val4);
		SwaetScrollContainer swaetScrollContainer = new SwaetScrollContainer();
		((Drawable)swaetScrollContainer).RelativeSizeAxes = (Axes)3;
		((ScrollContainer<Drawable>)(object)swaetScrollContainer).ScrollbarVisible = true;
		((ScrollContainer<Drawable>)(object)swaetScrollContainer).ScrollbarOverlapsContent = false;
		chatScroll = swaetScrollContainer;
		FillFlowContainer val5 = new FillFlowContainer
		{
			RelativeSizeAxes = (Axes)1
		};
		((Container<Drawable>)(object)val5).AutoSizeAxes = (Axes)2;
		((FillFlowContainer<Drawable>)(object)val5).Direction = (FillDirection)2;
		((FillFlowContainer<Drawable>)(object)val5).Spacing = new Vector2(0f, 3f);
		MarginPadding padding = default;
		padding.Horizontal = 20f;
		padding.Vertical = 10f;
		((Container<Drawable>)(object)val5).Padding = padding;
		chatFlow = val5;
		((Container<Drawable>)(object)chatScroll).Add((Drawable)chatFlow);
		((Container<Drawable>)(object)val2).Add((Drawable)chatScroll);
		Container val6 = new Container();
		((Drawable)val6).Anchor = (Anchor)18;
		((Drawable)val6).Origin = (Anchor)18;
		((Drawable)val6).Width = 270f;
		((Container<Drawable>)(object)val6).AutoSizeAxes = (Axes)2;
		((Drawable)val6).Alpha = 0f;
		((Container<Drawable>)(object)val6).Children = new Drawable[2]
		{
			(Drawable)new SpriteIcon
			{
				Icon = OsuIcon.Heart,
				Size = new Vector2(18f),
				Anchor = (Anchor)17,
				Origin = (Anchor)17,
				Colour = (ColourInfo)(new Color4(byte.MaxValue, (byte)128, (byte)184, (byte)115))
			},
			(Drawable)new OsuSpriteText
			{
				Text = (LocalisableString)("她在这里，等你先开口。"),
				Font = SwaetTheme.Chinese(12f, (FontWeight)500),
				Colour = (ColourInfo)(SwaetTheme.TextFaint),
				Anchor = (Anchor)17,
				Origin = (Anchor)17,
				Y = 30f
			}
		};
		emptyState = val6;
		((Container<Drawable>)(object)val2).Add((Drawable)emptyState);
		historyView = new Container
		{
			RelativeSizeAxes = (Axes)3,
			Alpha = 0f
		};
		SwaetScrollContainer swaetScrollContainer2 = new SwaetScrollContainer();
		((Drawable)swaetScrollContainer2).RelativeSizeAxes = (Axes)3;
		((ScrollContainer<Drawable>)(object)swaetScrollContainer2).ScrollbarVisible = true;
		((ScrollContainer<Drawable>)(object)swaetScrollContainer2).ScrollbarOverlapsContent = false;
		historyScroll = swaetScrollContainer2;
		FillFlowContainer val7 = new FillFlowContainer
		{
			RelativeSizeAxes = (Axes)1
		};
		((Container<Drawable>)(object)val7).AutoSizeAxes = (Axes)2;
		((FillFlowContainer<Drawable>)(object)val7).Direction = (FillDirection)2;
		((FillFlowContainer<Drawable>)(object)val7).Spacing = new Vector2(0f, 6f);
		padding = default;
		padding.Horizontal = 20f;
		padding.Vertical = 10f;
		((Container<Drawable>)(object)val7).Padding = padding;
		historyFlow = val7;
		((Container<Drawable>)(object)historyScroll).Add((Drawable)historyFlow);
		((Container<Drawable>)(object)historyView).Add((Drawable)historyScroll);
		((Container<Drawable>)(object)val2).Add((Drawable)historyView);
		return val2;
	}

	private Container buildQuoteBar()
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		//IL_000c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0017: Unknown result type (might be due to invalid IL or missing references)
		//IL_0024: Unknown result type (might be due to invalid IL or missing references)
		//IL_0036: Unknown result type (might be due to invalid IL or missing references)
		//IL_0037: Unknown result type (might be due to invalid IL or missing references)
		//IL_003d: Expected Obj, but got Unknown
		//IL_003d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0042: Unknown result type (might be due to invalid IL or missing references)
		//IL_0049: Unknown result type (might be due to invalid IL or missing references)
		//IL_0050: Expected Obj, but got Unknown
		//IL_0050: Unknown result type (might be due to invalid IL or missing references)
		//IL_005b: Expected Obj, but got Unknown
		//IL_005c: Expected Obj, but got Unknown
		//IL_0062: Unknown result type (might be due to invalid IL or missing references)
		//IL_0067: Unknown result type (might be due to invalid IL or missing references)
		//IL_006e: Unknown result type (might be due to invalid IL or missing references)
		//IL_007d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0082: Unknown result type (might be due to invalid IL or missing references)
		//IL_0091: Expected Obj, but got Unknown
		//IL_0097: Unknown result type (might be due to invalid IL or missing references)
		//IL_009c: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a4: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ac: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b3: Unknown result type (might be due to invalid IL or missing references)
		//IL_00be: Unknown result type (might be due to invalid IL or missing references)
		//IL_00bf: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c4: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d3: Expected Obj, but got Unknown
		//IL_00d3: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d8: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e0: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e8: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f3: Unknown result type (might be due to invalid IL or missing references)
		//IL_00fd: Unknown result type (might be due to invalid IL or missing references)
		//IL_0104: Expected Obj, but got Unknown
		//IL_0104: Unknown result type (might be due to invalid IL or missing references)
		//IL_010b: Expected Obj, but got Unknown
		//IL_010b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0116: Unknown result type (might be due to invalid IL or missing references)
		//IL_0120: Expected Obj, but got Unknown
		//IL_0121: Expected Obj, but got Unknown
		//IL_0127: Unknown result type (might be due to invalid IL or missing references)
		//IL_012c: Unknown result type (might be due to invalid IL or missing references)
		//IL_012d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0137: Unknown result type (might be due to invalid IL or missing references)
		//IL_013d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0147: Unknown result type (might be due to invalid IL or missing references)
		//IL_0148: Unknown result type (might be due to invalid IL or missing references)
		//IL_014d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0157: Unknown result type (might be due to invalid IL or missing references)
		//IL_015f: Unknown result type (might be due to invalid IL or missing references)
		//IL_016c: Expected Obj, but got Unknown
		//IL_016d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0172: Unknown result type (might be due to invalid IL or missing references)
		//IL_0178: Unknown result type (might be due to invalid IL or missing references)
		//IL_0182: Unknown result type (might be due to invalid IL or missing references)
		//IL_018d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0197: Unknown result type (might be due to invalid IL or missing references)
		//IL_0198: Unknown result type (might be due to invalid IL or missing references)
		//IL_019d: Unknown result type (might be due to invalid IL or missing references)
		//IL_01a7: Unknown result type (might be due to invalid IL or missing references)
		//IL_01af: Unknown result type (might be due to invalid IL or missing references)
		//IL_01bc: Expected Obj, but got Unknown
		//IL_01c8: Unknown result type (might be due to invalid IL or missing references)
		//IL_01d2: Expected Obj, but got Unknown
		//IL_01d9: Unknown result type (might be due to invalid IL or missing references)
		//IL_01e3: Expected Obj, but got Unknown
		//IL_01e3: Unknown result type (might be due to invalid IL or missing references)
		//IL_021a: Unknown result type (might be due to invalid IL or missing references)
		//IL_022b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0235: Expected Obj, but got Unknown
		//IL_0235: Unknown result type (might be due to invalid IL or missing references)
		//IL_0237: Unknown result type (might be due to invalid IL or missing references)
		//IL_0241: Expected Obj, but got Unknown
		//IL_0241: Expected Obj, but got Unknown
		//IL_0242: Expected Obj, but got Unknown
		Container val = new Container
		{
			RelativeSizeAxes = (Axes)1,
			Height = 30f,
			Alpha = 0f
		};
		MarginPadding padding = default;
		padding.Horizontal = 20f;
		((Container<Drawable>)val).Padding = padding;
		Container val2 = new Container
		{
			RelativeSizeAxes = (Axes)3
		};
		((Container<Drawable>)val2).Masking = true;
		((Container<Drawable>)val2).CornerRadius = 5f;
		Container val3 = val2;
		((Container<Drawable>)(object)val3).Add((Drawable)new Box
		{
			RelativeSizeAxes = (Axes)3,
			Colour = (ColourInfo)(new Color4(byte.MaxValue, (byte)102, (byte)170, (byte)22))
		});
		((Container<Drawable>)(object)val3).Add((Drawable)new Box
		{
			Anchor = (Anchor)10,
			Origin = (Anchor)10,
			RelativeSizeAxes = (Axes)2,
			Width = 2f,
			Colour = (ColourInfo)(SwaetTheme.Pink)
		});
		FillFlowContainer val4 = new FillFlowContainer
		{
			Anchor = (Anchor)10,
			Origin = (Anchor)10,
			Position = new Vector2(10f, 0f)
		};
		((Container<Drawable>)val4).AutoSizeAxes = (Axes)3;
		((FillFlowContainer<Drawable>)val4).Direction = (FillDirection)1;
		((FillFlowContainer<Drawable>)val4).Spacing = new Vector2(6f, 0f);
		FillFlowContainer val5 = val4;
		((Container<Drawable>)(object)val5).Add((Drawable)new SpriteIcon
		{
			Icon = OsuIcon.Chat,
			Size = new Vector2(11f),
			Colour = (ColourInfo)(SwaetTheme.PinkSoft),
			Anchor = (Anchor)10,
			Origin = (Anchor)10
		});
		quoteBarText = new OsuSpriteText
		{
			Text = (LocalisableString)(""),
			Font = SwaetTheme.Chinese(10.5f, (FontWeight)600),
			Colour = (ColourInfo)(SwaetTheme.TextMuted),
			Anchor = (Anchor)10,
			Origin = (Anchor)10
		};
		((Container<Drawable>)(object)val5).Add((Drawable)quoteBarText);
		((Container<Drawable>)(object)val3).Add((Drawable)val5);
		SwaetIconButton swaetIconButton = new SwaetIconButton(OsuIcon.Cross, CancelQuote, 24f);
		((Drawable)swaetIconButton).Anchor = (Anchor)34;
		((Drawable)swaetIconButton).Origin = (Anchor)34;
		((Drawable)swaetIconButton).Position = new Vector2(-4f, 0f);
		((Container<Drawable>)(object)val3).Add((Drawable)swaetIconButton);
		((Container<Drawable>)val).Add((Drawable)val3);
		return val;
	}

	private Container buildComposer()
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		//IL_000c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0019: Unknown result type (might be due to invalid IL or missing references)
		//IL_0037: Unknown result type (might be due to invalid IL or missing references)
		//IL_0038: Unknown result type (might be due to invalid IL or missing references)
		//IL_003e: Expected Obj, but got Unknown
		//IL_006a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0097: Unknown result type (might be due to invalid IL or missing references)
		//IL_00cc: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d3: Unknown result type (might be due to invalid IL or missing references)
		//IL_00dd: Expected Obj, but got Unknown
		//IL_00dd: Expected Obj, but got Unknown
		//IL_00dd: Unknown result type (might be due to invalid IL or missing references)
		//IL_011b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0125: Unknown result type (might be due to invalid IL or missing references)
		//IL_0127: Unknown result type (might be due to invalid IL or missing references)
		//IL_0131: Expected Obj, but got Unknown
		//IL_0131: Expected Obj, but got Unknown
		//IL_0132: Expected Obj, but got Unknown
		Container val = new Container
		{
			RelativeSizeAxes = (Axes)1,
			Height = 44f
		};
		MarginPadding padding = default;
		padding.Horizontal = 20f;
		padding.Bottom = 4f;
		((Container<Drawable>)val).Padding = padding;
		SwaetTextBox swaetTextBox = new SwaetTextBox
		{
			FontSize = 14f
		};
		SwaetTextBox swaetTextBox2 = swaetTextBox;
		((Drawable)swaetTextBox2).Anchor = (Anchor)9;
		((Drawable)swaetTextBox2).Origin = (Anchor)9;
		((Drawable)swaetTextBox2).Position = new Vector2(0f, 2f);
		((Drawable)swaetTextBox2).Height = 40f;
		((Drawable)swaetTextBox2).RelativeSizeAxes = (Axes)1;
		((Drawable)swaetTextBox2).Width = 0.86f;
		((TextBox)swaetTextBox2).PlaceholderText = (LocalisableString)("和她说点什么…");
		swaetTextBox2.OnSend = send;
		swaetTextBox2.OnEscape = Close;
		input = swaetTextBox2;
		((Container<Drawable>)val).Add((Drawable)input);
		SwaetIconButton swaetIconButton = new SwaetIconButton(FontAwesome.Solid.PaperPlane, () =>
		{
			send(((TextBox)input).Text);
		})
		{
			Accent = true
		};
		((Drawable)swaetIconButton).Anchor = (Anchor)34;
		((Drawable)swaetIconButton).Origin = (Anchor)34;
		((Drawable)swaetIconButton).Position = new Vector2(0f, 0f);
		((Container<Drawable>)val).Add((Drawable)swaetIconButton);
		return val;
	}

	private Container buildFooter()
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		//IL_000c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0017: Unknown result type (might be due to invalid IL or missing references)
		//IL_0018: Unknown result type (might be due to invalid IL or missing references)
		//IL_001d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0024: Unknown result type (might be due to invalid IL or missing references)
		//IL_002f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0030: Unknown result type (might be due to invalid IL or missing references)
		//IL_0035: Unknown result type (might be due to invalid IL or missing references)
		//IL_0044: Expected Obj, but got Unknown
		//IL_0044: Expected Obj, but got Unknown
		//IL_0044: Unknown result type (might be due to invalid IL or missing references)
		//IL_0049: Unknown result type (might be due to invalid IL or missing references)
		//IL_0051: Unknown result type (might be due to invalid IL or missing references)
		//IL_0059: Unknown result type (might be due to invalid IL or missing references)
		//IL_0064: Unknown result type (might be due to invalid IL or missing references)
		//IL_006e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0075: Expected Obj, but got Unknown
		//IL_0075: Unknown result type (might be due to invalid IL or missing references)
		//IL_007c: Expected Obj, but got Unknown
		//IL_007c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0087: Unknown result type (might be due to invalid IL or missing references)
		//IL_0091: Expected Obj, but got Unknown
		//IL_0092: Expected Obj, but got Unknown
		//IL_0093: Unknown result type (might be due to invalid IL or missing references)
		//IL_00bf: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c9: Expected Obj, but got Unknown
		//IL_00cf: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ea: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f4: Expected Obj, but got Unknown
		//IL_00f4: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f6: Unknown result type (might be due to invalid IL or missing references)
		//IL_0100: Expected Obj, but got Unknown
		//IL_0100: Expected Obj, but got Unknown
		//IL_0100: Unknown result type (might be due to invalid IL or missing references)
		//IL_013e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0148: Unknown result type (might be due to invalid IL or missing references)
		//IL_014a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0154: Expected Obj, but got Unknown
		//IL_0154: Expected Obj, but got Unknown
		//IL_0155: Expected Obj, but got Unknown
		Container val = new Container
		{
			RelativeSizeAxes = (Axes)1,
			Height = 40f
		};
		((Container<Drawable>)val).Add((Drawable)new Box
		{
			RelativeSizeAxes = (Axes)1,
			Height = 1f,
			Colour = (ColourInfo)(SwaetTheme.Divider)
		});
		FillFlowContainer val2 = new FillFlowContainer
		{
			Anchor = (Anchor)10,
			Origin = (Anchor)10,
			Position = new Vector2(20f, 0f)
		};
		((Container<Drawable>)val2).AutoSizeAxes = (Axes)3;
		((FillFlowContainer<Drawable>)val2).Direction = (FillDirection)1;
		((FillFlowContainer<Drawable>)val2).Spacing = new Vector2(4f, 0f);
		FillFlowContainer val3 = val2;
		historyButton = new SwaetIconButton(OsuIcon.Clock, toggleHistory, 26f);
		((Container<Drawable>)(object)val3).Add((Drawable)historyButton);
		((Container<Drawable>)(object)val3).Add((Drawable)new SwaetIconButton(OsuIcon.Input, () =>
		{
			OpenSettings(SwaetSettingsCategory.Hotkeys);
		}, 26f));
		((Container<Drawable>)val).Add((Drawable)val3);
		SwaetIconButton swaetIconButton = new SwaetIconButton(OsuIcon.Settings, () =>
		{
			OpenSettings();
		}, 28f)
		{
			Accent = true
		};
		((Drawable)swaetIconButton).Anchor = (Anchor)34;
		((Drawable)swaetIconButton).Origin = (Anchor)34;
		((Drawable)swaetIconButton).Position = new Vector2(-20f, 0f);
		((Container<Drawable>)val).Add((Drawable)swaetIconButton);
		return val;
	}

	private Container buildTab()
	{
		//IL_0022: Unknown result type (might be due to invalid IL or missing references)
		//IL_0034: Unknown result type (might be due to invalid IL or missing references)
		//IL_0039: Unknown result type (might be due to invalid IL or missing references)
		//IL_0040: Unknown result type (might be due to invalid IL or missing references)
		//IL_004c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0051: Unknown result type (might be due to invalid IL or missing references)
		//IL_0061: Unknown result type (might be due to invalid IL or missing references)
		//IL_0066: Unknown result type (might be due to invalid IL or missing references)
		//IL_006b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0076: Expected Obj, but got Unknown
		//IL_0078: Unknown result type (might be due to invalid IL or missing references)
		//IL_007d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0085: Unknown result type (might be due to invalid IL or missing references)
		//IL_008d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0098: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a3: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b5: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ba: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c5: Expected Obj, but got Unknown
		//IL_00c9: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ce: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d4: Unknown result type (might be due to invalid IL or missing references)
		//IL_00de: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e9: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f3: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f4: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f9: Unknown result type (might be due to invalid IL or missing references)
		//IL_0103: Unknown result type (might be due to invalid IL or missing references)
		//IL_010b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0113: Unknown result type (might be due to invalid IL or missing references)
		//IL_011e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0120: Expected Obj, but got Unknown
		//IL_0125: Expected Obj, but got Unknown
		//IL_0126: Unknown result type (might be due to invalid IL or missing references)
		//IL_012c: Expected Obj, but got Unknown
		//IL_0139: Unknown result type (might be due to invalid IL or missing references)
		//IL_013f: Expected Obj, but got Unknown
		SidebarTabButton sidebarTabButton = new SidebarTabButton(this);
		((Drawable)sidebarTabButton).Anchor = (Anchor)9;
		((Drawable)sidebarTabButton).Origin = (Anchor)9;
		((Drawable)sidebarTabButton).Size = new Vector2(26f, 64f);
		Drawable[] array = new Drawable[3]
		{
			(Drawable)new Box
			{
				RelativeSizeAxes = (Axes)3,
				Colour = ColourInfo.GradientVertical((SRGBColour)(new Color4((byte)46, (byte)21, (byte)36, (byte)245)), (SRGBColour)(new Color4((byte)22, (byte)11, (byte)19, (byte)248)))
			},
			(Drawable)new Box
			{
				Anchor = (Anchor)18,
				Origin = (Anchor)18,
				Width = 2f,
				Height = 24f,
				Colour = (ColourInfo)(new Color4(byte.MaxValue, (byte)102, (byte)170, (byte)160))
			},
			default
		};
		SpriteText val = new SpriteText
		{
			Text = (LocalisableString)("‹"),
			Font = SwaetTheme.Ui(22f, (FontWeight)600),
			Colour = (ColourInfo)(SwaetTheme.PinkSoft),
			Anchor = (Anchor)18,
			Origin = (Anchor)18,
			Y = -2f
		};
		SpriteText val2 = val;
		tabChevron = val;
		array[2] = (Drawable)val2;
		((Container<Drawable>)(object)sidebarTabButton).Children = array;
		return (Container)sidebarTabButton;
	}

	protected override void Update()
	{
		//IL_016b: Unknown result type (might be due to invalid IL or missing references)
		base.Update();
		try
		{
			portraitOverlay?.TickPortraitState();
			musicPlayer?.TickAutoAdvance();
			if (this.DrawWidth < 2f || this.DrawHeight < 2f)
			{
				return;
			}
			if ((double)this.DrawWidth != lastLayoutWidth || (double)this.DrawHeight != lastLayoutHeight)
			{
				layoutDirty = true;
			}
			if (config.SidebarDockedRight != lastDockRight)
			{
				layoutDirty = true;
			}
			if (layoutDirty)
			{
				updateLayout(!IsOpen);
			}
			SwaetMusicPlayer swaetMusicPlayer = musicPlayer;
			if (swaetMusicPlayer != null && swaetMusicPlayer.IsOpen && ((Drawable)musicPlayer).Alpha > 0.9f && avatar != null && musicHost != null && panel != null)
			{
				float drawWidth = ((Drawable)musicHost).DrawWidth;
				float width = ((Drawable)avatar).Width;
				if (drawWidth > 1f && width > 1f)
				{
					float num = drawWidth + 20f + width;
					float num2 = Math.Max(20f, (((Drawable)panel).DrawWidth - num) * 0.5f);
					((Drawable)musicHost).X = num2;
					((Drawable)avatar).X = num2 + drawWidth + 20f;
				}
			}
			updateTab(instant: false);
			layoutHeader();
			bool flag = thinkingUntil > this.Time.Current;
			((Drawable)thinkingText).Alpha = (flag ? 1 : 0);
			updateEmptyState();
			updateStatus();
			if (IsOpen && !SettingsOpen)
			{
				pollAvatarStroke();
			}
			else
			{
				resetAvatarStroke();
			}
			pollDismissGestures();
		}
		catch (Exception e)
		{
			SwaetLog.Error(e, "侧边栏布局更新失败（已忽略）");
		}
	}

	private void updateLayout(bool instant)
	{
		//IL_0070: Unknown result type (might be due to invalid IL or missing references)
		//IL_0075: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ab: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b0: Unknown result type (might be due to invalid IL or missing references)
		//IL_00bc: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a4: Unknown result type (might be due to invalid IL or missing references)
		//IL_0090: Unknown result type (might be due to invalid IL or missing references)
		//IL_010b: Unknown result type (might be due to invalid IL or missing references)
		//IL_011c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0138: Unknown result type (might be due to invalid IL or missing references)
		//IL_014b: Unknown result type (might be due to invalid IL or missing references)
		//IL_02ef: Unknown result type (might be due to invalid IL or missing references)
		//IL_02f5: Unknown result type (might be due to invalid IL or missing references)
		//IL_0365: Unknown result type (might be due to invalid IL or missing references)
		//IL_0379: Unknown result type (might be due to invalid IL or missing references)
		//IL_04e4: Unknown result type (might be due to invalid IL or missing references)
		//IL_04f5: Unknown result type (might be due to invalid IL or missing references)
		//IL_045c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0470: Unknown result type (might be due to invalid IL or missing references)
		//IL_04c1: Unknown result type (might be due to invalid IL or missing references)
		//IL_04d3: Unknown result type (might be due to invalid IL or missing references)
		if (this.DrawWidth < 2f || this.DrawHeight < 2f)
		{
			return;
		}
		lastLayoutWidth = this.DrawWidth;
		lastLayoutHeight = this.DrawHeight;
		float num = (fullscreen ? this.DrawWidth : Math.Clamp(this.DrawWidth * 0.5f, 480f, 720f));
		float drawHeight = this.DrawHeight;
		panelSize = new Vector2(num, drawHeight);
		panelPosition = (Vector2)(fullscreen ? Vector2.Zero : (config.SidebarDockedRight ? new Vector2(this.DrawWidth - num, 0f) : Vector2.Zero));
		((Drawable)panel).Size = panelSize;
		((Container<Drawable>)(object)panel).CornerRadius = (fullscreen ? 0f : 12f);
		((Container<Drawable>)(object)panel).BorderThickness = ((!fullscreen) ? 1 : 0);
		((Drawable)inputShield).Position = panelPosition;
		((Drawable)inputShield).Size = panelSize;
		if (instant || !IsOpen)
		{
			((Drawable)panel).Position = panelPosition;
		}
		else
		{
			TransformableExtensions.MoveTo<Container>(panel, panelPosition, 230.0, (Easing)13);
		}
		((Drawable)header).Width = 1f;
		((Drawable)hero).Width = 1f;
		((Drawable)footer).Width = 1f;
		float num2 = (fullscreen ? Math.Min(num - 96f, 980f) : num);
		float num3 = (fullscreen ? ((num - num2) * 0.5f) : 0f);
		float num4 = 20f;
		float num5 = Math.Clamp(num * 0.3f, 200f, 260f);
		float num6 = Math.Max(240f, num2 - num4 - num5);
		((Drawable)body).X = num3;
		((Drawable)body).Width = num6 / num;
		((Drawable)composer).X = num3;
		((Drawable)composer).Width = num6 / num;
		float num7 = 204f;
		float num8 = drawHeight - 40f;
		float num9 = num8 - 44f;
		float num10 = ((quotedMessage != null) ? 36f : 0f);
		((Drawable)hero).Y = 56f;
		((Drawable)body).Y = num7;
		((Drawable)footer).Y = num8;
		((Drawable)composer).Y = num9;
		((Drawable)body).Height = Math.Max(80f, num9 - num7 - num10);
		if (musicHost != null)
		{
			float num11 = num7 - 12f;
			float num12 = num9 - 8f;
			float num13 = num6;
			float num14 = Math.Max(220f, num12 - num11);
			((Container<Drawable>)(object)musicHost).Padding = default;
			((Drawable)musicHost).X = num3;
			((Drawable)musicHost).Y = num11;
			((Drawable)musicHost).Width = num13 / num;
			((Drawable)musicHost).Height = num14;
			if (musicPlayer != null)
			{
				((Drawable)musicPlayer).RelativeSizeAxes = (Axes)0;
				((Drawable)musicPlayer).Anchor = (Anchor)9;
				((Drawable)musicPlayer).Origin = (Anchor)9;
				((Drawable)musicPlayer).Position = Vector2.Zero;
				((Drawable)musicPlayer).Size = new Vector2(num13, num14);
			}
		}
		layoutHeader();
		if (quoteBar != null)
		{
			((Drawable)quoteBar).X = num3;
			((Drawable)quoteBar).Width = num6 / num;
			((Drawable)quoteBar).Y = num9 - 32f;
		}
		if (input != null)
		{
			float num15 = Math.Max(1f, num6 - 40f);
			((Drawable)input).Width = Math.Clamp((num15 - 46f) / num15, 0.62f, 0.93f);
		}
		if (avatar != null && petSprite != null)
		{
			float num16 = num7;
			float num17 = Math.Max(160f, num9 - num7 - 8f);
			((Drawable)avatar).Anchor = (Anchor)9;
			((Drawable)avatar).Origin = (Anchor)9;
			((Drawable)avatar).Position = new Vector2(num3 + num2 - num4 - num5, num16);
			((Drawable)avatar).Size = new Vector2(num5, num17);
			((Drawable)petSprite).RelativeSizeAxes = (Axes)0;
			// 立绘是 2048 正方形、角色只占中间约 1/4 宽，盒子可以比卡片宽：
			// 卡片是 Masking 的，多出来的透明边会被裁掉，角色正好落在卡片里。
			float num18 = Math.Min(num17 * 0.98f, num5 * 3.8f);
			((Drawable)petSprite).Anchor = (Anchor)17;
			((Drawable)petSprite).Origin = (Anchor)17;
			((Drawable)petSprite).Position = new Vector2(0f, 2f);
			((Drawable)petSprite).Size = new Vector2(num18);
		}
		((Drawable)settingsSidebar).Position = panelPosition;
		((Drawable)settingsSidebar).Size = panelSize;
		lastDockRight = config.SidebarDockedRight;
		layoutDirty = false;
		SwaetLog.Log($"侧边栏布局：{(fullscreen ? "全屏聊天" : ("吸附=" + (config.SidebarDockedRight ? "右" : "左")))} 宽={num:F0} 高={drawHeight:F0} 位置=({panelPosition.X:F0},{panelPosition.Y:F0})");
	}

	private void layoutHeader()
	{
		if (brandFlow != null && metaFlow != null && musicBar != null && !(((Drawable)brandFlow).DrawWidth <= 1f))
		{
			((Drawable)metaFlow).X = 20f + ((Drawable)brandFlow).DrawWidth + 12f;
			float num = ((Drawable)metaFlow).X + Math.Max(34f, ((Drawable)metaFlow).DrawWidth) + 14f;
			((Drawable)musicBar).X = num;
			((Drawable)musicBar).Width = Math.Clamp(panelSize.X - num - 96f, 150f, 430f);
			musicBar.Compact = ((Drawable)musicBar).Width < 280f;
		}
	}

	private void ToggleFullscreen()
	{
		//IL_003c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0035: Unknown result type (might be due to invalid IL or missing references)
		if (!IsOpen)
		{
			return;
		}
		fullscreen = !fullscreen;
		layoutDirty = true;
		if (fullscreenButton != null)
		{
			fullscreenButton.Icon = (fullscreen ? OsuIcon.CollapseA : OsuIcon.ExpandA);
		}
		applyFullscreenChrome(instant: false);
		updateLayout(instant: false);
		SwaetLog.Log(fullscreen ? "侧边栏：进入全屏聊天（保留立绘和底栏）" : "侧边栏：退出全屏聊天");
		this.Scheduler.AddDelayed((Action)(() =>
		{
			SwaetMusicPlayer swaetMusicPlayer = musicPlayer;
			if (swaetMusicPlayer == null || !swaetMusicPlayer.IsOpen)
			{
				input?.FocusInput();
			}
		}), 260.0, false);
	}

	private void applyFullscreenChrome(bool instant)
	{
		//IL_0058: Unknown result type (might be due to invalid IL or missing references)
		//IL_005e: Invalid comparison between Unknown and I4
		if (hero == null || footer == null)
		{
			return;
		}
		((Drawable)hero).Show();
		((Drawable)footer).Show();
		if (fullscreen || IsOpen)
		{
			Container val = tab;
			if (val != null)
			{
				((Drawable)val).Hide();
			}
			return;
		}
		SettingsOverlay val2 = nativeSettings;
		if (val2 == null || (int)((VisibilityContainer)val2).State.Value != 1)
		{
			Container val3 = tab;
			if (val3 != null)
			{
				((Drawable)val3).Show();
			}
			Container val4 = tab;
			if (val4 != null)
			{
				TransformableExtensions.FadeTo<Container>(val4, 1f, (double)((!instant) ? 180 : 0), (Easing)13);
			}
		}
	}

	private void ToggleMusic()
	{
		if (!IsOpen)
		{
			Open();
		}
		if (IsOpen && musicPlayer != null)
		{
			if (musicPlayer.IsOpen)
			{
				musicPlayer.Close();
			}
			else
			{
				input?.UnfocusInput();
				musicPlayer.Open();
			}
			if (musicDisc != null)
			{
				musicDisc.Active = musicPlayer.IsOpen;
			}
		}
	}

	private void onMusicOpenChanged(bool open)
	{
		if (musicDisc != null)
		{
			musicDisc.Active = open;
		}
		if (musicHost != null)
		{
			((Drawable)musicHost).X = ((!open) ? (-10000) : 0);
			if (open && body != null)
			{
				((Drawable)musicHost).Y = ((Drawable)body).Y;
			}
		}
		if (body != null)
		{
			if (open)
			{
				((Drawable)body).Hide();
			}
			else
			{
				((Drawable)body).Show();
			}
		}
		if (composer != null)
		{
			if (open)
			{
				((Drawable)composer).Hide();
			}
			else
			{
				((Drawable)composer).Show();
			}
		}
		if (quoteBar != null)
		{
			if (open)
			{
				((Drawable)quoteBar).Hide();
			}
			else if (quotedMessage != null)
			{
				((Drawable)quoteBar).Show();
			}
		}
		if (open)
		{
			input?.UnfocusInput();
		}
	}

	private void updateTabChevron()
	{
		//IL_0048: Unknown result type (might be due to invalid IL or missing references)
		if (tabChevron != null)
		{
			SpriteText val = tabChevron;
			string text;
			if (config.SidebarDockedRight)
			{
				text = (IsOpen ? "›" : "‹");
			}
			else
			{
				text = (IsOpen ? "‹" : "›");
			}
			val.Text = (LocalisableString)(text);
		}
	}

	private void updateTab(bool instant)
	{
		//IL_0054: Unknown result type (might be due to invalid IL or missing references)
		//IL_005d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0062: Unknown result type (might be due to invalid IL or missing references)
		//IL_0063: Unknown result type (might be due to invalid IL or missing references)
		//IL_0068: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a7: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a8: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a0: Unknown result type (might be due to invalid IL or missing references)
		//IL_0078: Unknown result type (might be due to invalid IL or missing references)
		//IL_0079: Unknown result type (might be due to invalid IL or missing references)
		//IL_0084: Unknown result type (might be due to invalid IL or missing references)
		if (tab == null || this.DrawWidth < 2f)
		{
			return;
		}
		float num = (config.SidebarDockedRight ? (this.DrawWidth - 26f + 6f) : (-6f));
		float num2 = this.DrawHeight / 2f - 32f;
		Vector2 val = new Vector2(num, num2);
		if (!instant)
		{
			Vector2 val2 = lastTabTarget - val;
			if (!(val2.Length < 0.5f))
			{
				lastTabTarget = val;
				TransformableExtensions.MoveTo<Container>(tab, val, 300.0, (Easing)13);
				return;
			}
		}
		if (instant)
		{
			((Drawable)tab).Position = val;
		}
		lastTabTarget = val;
	}

	private void updateEmptyState()
	{
		if (emptyState != null && !(((Drawable)emptyState).Alpha <= 0.001f))
		{
			((Drawable)emptyState).Y = 0f;
		}
	}

	private void updateStatus()
	{
		//IL_0099: Unknown result type (might be due to invalid IL or missing references)
		//IL_00cd: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d4: Unknown result type (might be due to invalid IL or missing references)
		//IL_0135: Unknown result type (might be due to invalid IL or missing references)
		//IL_013c: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e8: Unknown result type (might be due to invalid IL or missing references)
		//IL_0150: Unknown result type (might be due to invalid IL or missing references)
		//IL_01c2: Unknown result type (might be due to invalid IL or missing references)
		//IL_01db: Unknown result type (might be due to invalid IL or missing references)
		//IL_024e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0267: Unknown result type (might be due to invalid IL or missing references)
		//IL_0211: Unknown result type (might be due to invalid IL or missing references)
		//IL_022a: Unknown result type (might be due to invalid IL or missing references)
		if (greeting == null)
		{
			return;
		}
		int hour = DateTime.Now.Hour;
		OsuSpriteText val = greeting;
		string text;
		switch (hour)
		{
		case 5:
		case 6:
		case 7:
		case 8:
		case 9:
		case 10:
			text = "早上好，主人";
			break;
		case 11:
		case 12:
		case 13:
			text = "中午好，主人";
			break;
		case 14:
		case 15:
		case 16:
		case 17:
			text = "下午好，主人";
			break;
		case 18:
		case 19:
		case 20:
		case 21:
		case 22:
			text = "晚上好，主人";
			break;
		default:
			text = "这么晚还没睡？";
			break;
		}
		((SpriteText)val).Text = (LocalisableString)(text);
		GameplayWatcher watcher = SwaetPlugin.Instance.Watcher;
		string text2 = ((watcher != null && watcher.InGameplay) ? "你在打图，我看着。" : "我在。想说什么都可以。");
		if (((SpriteText)statusLine).Text != (LocalisableString)(text2))
		{
			((SpriteText)statusLine).Text = (LocalisableString)(text2);
		}
		// ★ 2026-12-12 用户：右边那个「好感」没用 → 改成她**当前的心情**（两个字，随程度变）
		var (moodKind, moodName, moodScore) = SwaetMood.Dominant();
		string text3 = "心情：" + moodName;
		if (((SpriteText)favorText).Text != (LocalisableString)(text3))
		{
			((SpriteText)favorText).Text = (LocalisableString)(text3);
		}
		if (favorFill != null)
		{
			((Drawable)favorFill).Width = Math.Clamp((float)moodScore, 0.04f, 1f);
			favorFill.Colour = moodKind switch
			{
				"annoyed" => new Color4((byte)255, (byte)110, (byte)110, byte.MaxValue),
				"down" => new Color4((byte)150, (byte)150, (byte)210, byte.MaxValue),
				"tired" => new Color4((byte)170, (byte)160, (byte)140, byte.MaxValue),
				"worried" => new Color4((byte)255, (byte)190, (byte)120, byte.MaxValue),
				"happy" => new Color4((byte)255, (byte)170, (byte)210, byte.MaxValue),
				"shy" => new Color4((byte)255, (byte)150, (byte)185, byte.MaxValue),
				"eager" => new Color4((byte)255, (byte)160, (byte)200, byte.MaxValue),
				_ => SwaetTheme.Pink,
			};
		}
		if (moodPill != null)
		{
			moodPill.SetState("♡ " + moodName,
				moodKind is "annoyed" or "down" or "tired"
					? new Color4((byte)255, (byte)120, (byte)120, (byte)26)
					: new Color4((byte)255, (byte)170, (byte)210, (byte)20),
				moodKind is "annoyed" or "down" or "tired"
					? new Color4((byte)255, (byte)160, (byte)160, byte.MaxValue)
					: SwaetTheme.PinkSoft);
		}
		if (onlinePill != null)
		{
			if (!config.Enabled)
			{
				onlinePill.SetState("OFFLINE", new Color4((byte)150, (byte)150, (byte)160, (byte)18), new Color4((byte)170, (byte)170, (byte)182, byte.MaxValue));
			}
			else if (string.IsNullOrWhiteSpace(config.ApiKey))
			{
				onlinePill.SetState("未连接", new Color4(byte.MaxValue, (byte)190, (byte)90, (byte)20), new Color4(byte.MaxValue, (byte)205, (byte)130, byte.MaxValue));
			}
			else
			{
				onlinePill.SetState("ONLINE", new Color4((byte)120, byte.MaxValue, (byte)190, (byte)22), new Color4((byte)150, byte.MaxValue, (byte)196, byte.MaxValue));
			}
		}
	}

	private void applyPortrait(string textureName)
	{
		if (petSprite != null && textures != null && !string.IsNullOrWhiteSpace(textureName))
		{
			Texture val = textures.Get(textureName);
			if (val != null)
			{
				petSprite.Texture = val;
			}
		}
	}

	private void setAvatarHover(bool hovered)
	{
		if (avatarHovered != hovered)
		{
			avatarHovered = hovered;
			TransformableExtensions.ScaleTo<Container>(avatar, 1f, 180.0, (Easing)13);
			TransformableExtensions.FadeTo<OsuSpriteText>(avatarHint, (float)(hovered ? 1 : 0), 160.0, (Easing)13);
		}
	}

	private void pollAvatarStroke()
	{
		//IL_002e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0033: Unknown result type (might be due to invalid IL or missing references)
		//IL_003b: Unknown result type (might be due to invalid IL or missing references)
		//IL_004c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0051: Unknown result type (might be due to invalid IL or missing references)
		//IL_0075: Unknown result type (might be due to invalid IL or missing references)
		//IL_0081: Unknown result type (might be due to invalid IL or missing references)
		//IL_0087: Unknown result type (might be due to invalid IL or missing references)
		//IL_0088: Unknown result type (might be due to invalid IL or missing references)
		//IL_0094: Unknown result type (might be due to invalid IL or missing references)
		//IL_009a: Unknown result type (might be due to invalid IL or missing references)
		//IL_009b: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a7: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ad: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ae: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e8: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ee: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ef: Unknown result type (might be due to invalid IL or missing references)
		//IL_0104: Unknown result type (might be due to invalid IL or missing references)
		//IL_010a: Unknown result type (might be due to invalid IL or missing references)
		//IL_010b: Unknown result type (might be due to invalid IL or missing references)
		//IL_00dc: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ba: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c0: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c1: Unknown result type (might be due to invalid IL or missing references)
		//IL_014f: Unknown result type (might be due to invalid IL or missing references)
		//IL_018d: Unknown result type (might be due to invalid IL or missing references)
		//IL_01b2: Unknown result type (might be due to invalid IL or missing references)
		//IL_01d8: Unknown result type (might be due to invalid IL or missing references)
		//IL_01df: Unknown result type (might be due to invalid IL or missing references)
		//IL_01e4: Unknown result type (might be due to invalid IL or missing references)
		//IL_01e9: Unknown result type (might be due to invalid IL or missing references)
		//IL_01ec: Unknown result type (might be due to invalid IL or missing references)
		//IL_01cc: Unknown result type (might be due to invalid IL or missing references)
		//IL_024b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0261: Unknown result type (might be due to invalid IL or missing references)
		//IL_0346: Unknown result type (might be due to invalid IL or missing references)
		//IL_026f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0363: Unknown result type (might be due to invalid IL or missing references)
		//IL_0285: Unknown result type (might be due to invalid IL or missing references)
		//IL_03b2: Unknown result type (might be due to invalid IL or missing references)
		//IL_03cf: Unknown result type (might be due to invalid IL or missing references)
		//IL_0397: Unknown result type (might be due to invalid IL or missing references)
		InputManager containingInputManager = this.GetContainingInputManager();
		if (containingInputManager == null || avatar == null || petSprite == null || avatarHint == null)
		{
			return;
		}
		Vector2 position = containingInputManager.CurrentState.Mouse.Position;
		setAvatarHover(((Drawable)avatar).ReceivePositionalInputAt(position));
		Quad screenSpaceDrawQuad = ((Drawable)petSprite).ScreenSpaceDrawQuad;
		if (screenSpaceDrawQuad.Width <= 1f || screenSpaceDrawQuad.Height <= 1f)
		{
			resetAvatarStroke();
			lastAvatarStrokeSample = position;
			return;
		}
		if (!(position.X >= screenSpaceDrawQuad.TopLeft.X) || !(position.X <= screenSpaceDrawQuad.BottomRight.X) || !(position.Y >= screenSpaceDrawQuad.TopLeft.Y) || !(position.Y <= screenSpaceDrawQuad.BottomRight.Y))
		{
			resetAvatarStroke();
			lastAvatarStrokeSample = position;
			return;
		}
		double num = (position.X - screenSpaceDrawQuad.TopLeft.X) / screenSpaceDrawQuad.Width;
		double v = (position.Y - screenSpaceDrawQuad.TopLeft.Y) / screenSpaceDrawQuad.Height;
		if (config.PetFlipHorizontal)
		{
			num = 1.0 - num;
		}
		SwaetPetZone swaetPetZone = SwaetPetting.HitTest(num, v);
		if (swaetPetZone == null)
		{
			resetAvatarStroke();
			lastAvatarStrokeSample = position;
			return;
		}
		if (avatarStrokePart != swaetPetZone.Id)
		{
			avatarStrokePart = swaetPetZone.Id;
			avatarStrokeDistance = 0.0;
			avatarStrokeStartedAt = this.Time.Current;
			avatarStrokeDirectionChanges = 0;
			avatarLastSignX = 0;
			avatarLastSignY = 0;
			lastAvatarStrokeSample = position;
			return;
		}
		if (!lastAvatarStrokeSample.HasValue)
		{
			lastAvatarStrokeSample = position;
			return;
		}
		Vector2 val = position - lastAvatarStrokeSample.Value;
		lastAvatarStrokeSample = position;
		double num2 = val.Length;
		double num3 = Math.Max(60.0, (double)screenSpaceDrawQuad.Height * 0.55);
		if (num2 >= 2.0 && num2 < num3)
		{
			avatarStrokeDistance += num2;
			int num4 = ((Math.Abs(val.X) >= 2f) ? Math.Sign(val.X) : 0);
			int num5 = ((Math.Abs(val.Y) >= 2f) ? Math.Sign(val.Y) : 0);
			if (num4 != 0)
			{
				if (avatarLastSignX != 0 && num4 != avatarLastSignX)
				{
					avatarStrokeDirectionChanges++;
				}
				avatarLastSignX = num4;
			}
			if (num5 != 0)
			{
				if (avatarLastSignY != 0 && num5 != avatarLastSignY)
				{
					avatarStrokeDirectionChanges++;
				}
				avatarLastSignY = num5;
			}
		}
		double num6 = (double)screenSpaceDrawQuad.Height * swaetPetZone.ThresholdRatio;
		bool flag = config.Favor >= swaetPetZone.FavorRequired;
		if (!flag)
		{
			num6 *= 1.35;
			if (avatarStrokeDirectionChanges < 3)
			{
				return;
			}
		}
		if (!(avatarStrokeDistance < num6) && avatarStrokeDirectionChanges >= 2 && !(this.Time.Current - avatarStrokeStartedAt < 600.0) && !(this.Time.Current - avatarLastPetTime < 6000.0) && (!avatarLastPartPetTime.TryGetValue(swaetPetZone.Id, out var value) || !(this.Time.Current - value < 12000.0)))
		{
			avatarLastPetTime = this.Time.Current;
			avatarLastPartPetTime[swaetPetZone.Id] = this.Time.Current;
			double value2 = avatarStrokeDistance;
			int value3 = avatarStrokeDirectionChanges;
			resetAvatarStroke();
			SwaetLog.Log($"侧边栏摸「{swaetPetZone.Name}」：蹭了 {value2:F0}px / 反向 {value3} 次 → 判定抚摸（好感 {config.Favor}，门槛 {swaetPetZone.FavorRequired}，{(flag ? "接受" : "拒绝")}）");
			SwaetPlugin.Instance.PetBodyPart(swaetPetZone.Id);
		}
	}

	private void resetAvatarStroke()
	{
		avatarStrokeDistance = 0.0;
		lastAvatarStrokeSample = null;
		avatarStrokePart = null;
		avatarStrokeStartedAt = 0.0;
		avatarStrokeDirectionChanges = 0;
		avatarLastSignX = 0;
		avatarLastSignY = 0;
		if (avatarHovered)
		{
			avatarHovered = false;
			TransformableExtensions.ScaleTo<Container>(avatar, 1f, 160.0, (Easing)13);
			TransformableExtensions.FadeTo<OsuSpriteText>(avatarHint, 0f, 140.0, (Easing)13);
		}
	}

	private void pollDismissGestures()
	{
		//IL_016e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0099: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c0: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c5: Unknown result type (might be due to invalid IL or missing references)
		//IL_00cd: Unknown result type (might be due to invalid IL or missing references)
		//IL_01b5: Unknown result type (might be due to invalid IL or missing references)
		//IL_00dc: Unknown result type (might be due to invalid IL or missing references)
		//IL_01dc: Unknown result type (might be due to invalid IL or missing references)
		//IL_01e1: Unknown result type (might be due to invalid IL or missing references)
		//IL_01e9: Unknown result type (might be due to invalid IL or missing references)
		//IL_01f6: Unknown result type (might be due to invalid IL or missing references)
		if (!IsOpen && !SettingsOpen)
		{
			lastEscapePressed = false;
			lastLeftPressed = false;
			return;
		}
		InputManager containingInputManager = this.GetContainingInputManager();
		if (containingInputManager == null)
		{
			return;
		}
		bool flag = containingInputManager.CurrentState.Keyboard.Keys.IsPressed((Key)50);
		bool flag2 = containingInputManager.CurrentState.Mouse.IsPressed((MouseButton)0);
		SwaetMusicPlayer swaetMusicPlayer = musicPlayer;
		if (swaetMusicPlayer != null && swaetMusicPlayer.IsOpen)
		{
			if (flag && !lastEscapePressed)
			{
				SwaetLog.Log("ESC → 收起音乐播放器");
				musicPlayer.Close();
			}
			if (flag2 && !lastLeftPressed && this.Time.Current >= openedAt + 280.0)
			{
				Vector2 position = containingInputManager.CurrentState.Mouse.Position;
				if (!((Drawable)panel).ReceivePositionalInputAt(position) && !((Drawable)tab).ReceivePositionalInputAt(position))
				{
					SwaetLog.Log("点击播放器外部 → 收起音乐播放器");
					musicPlayer.Close();
				}
			}
			lastEscapePressed = flag;
			lastLeftPressed = flag2;
			return;
		}
		SwaetMessageMenu swaetMessageMenu = messageMenu;
		if (swaetMessageMenu != null && swaetMessageMenu.IsOpen)
		{
			if (flag && !lastEscapePressed)
			{
				SwaetLog.Log("ESC → 关闭消息菜单");
				messageMenu.Close();
			}
			lastEscapePressed = flag;
			lastLeftPressed = flag2;
			return;
		}
		if (ignoreEscapeUntilRelease)
		{
			if (!flag)
			{
				ignoreEscapeUntilRelease = false;
			}
		}
		else if (flag && !lastEscapePressed && this.Time.Current >= openedAt + 280.0)
		{
			SwaetLog.Log("ESC → 收起侧边栏");
			Close();
		}
		lastEscapePressed = flag;
		if (flag2 && !lastLeftPressed && IsOpen && this.Time.Current >= openedAt + 280.0)
		{
			Vector2 position2 = containingInputManager.CurrentState.Mouse.Position;
			bool flag3 = ((Drawable)panel).ReceivePositionalInputAt(position2);
			bool flag4 = ((Drawable)tab).ReceivePositionalInputAt(position2);
			if (!flag3 && !flag4)
			{
				SwaetLog.Log("点击侧边栏外部 → 收起");
				Close();
			}
		}
		lastLeftPressed = flag2;
	}

	protected override bool OnKeyDown(KeyDownEvent e)
	{
		//IL_0001: Unknown result type (might be due to invalid IL or missing references)
		//IL_0008: Invalid comparison between Unknown and I4
		//IL_0035: Unknown result type (might be due to invalid IL or missing references)
		//IL_003c: Invalid comparison between Unknown and I4
		//IL_0068: Unknown result type (might be due to invalid IL or missing references)
		//IL_006f: Invalid comparison between Unknown and I4
		if ((int)((KeyboardEvent)e).Key == 50)
		{
			SwaetMusicPlayer swaetMusicPlayer = musicPlayer;
			if (swaetMusicPlayer != null && swaetMusicPlayer.IsOpen)
			{
				SwaetLog.Log("ESC（全局按键）→ 收起音乐播放器");
				musicPlayer.Close();
				return true;
			}
		}
		if ((int)((KeyboardEvent)e).Key == 50)
		{
			SwaetMessageMenu swaetMessageMenu = messageMenu;
			if (swaetMessageMenu != null && swaetMessageMenu.IsOpen)
			{
				SwaetLog.Log("ESC（全局按键）→ 关闭消息菜单");
				messageMenu.Close();
				return true;
			}
		}
		if ((int)((KeyboardEvent)e).Key == 50 && (IsOpen || SettingsOpen))
		{
			SwaetLog.Log("ESC（全局按键）→ 收起侧边栏");
			Close();
			return true;
		}
		return base.OnKeyDown(e);
	}

	protected override bool OnMouseDown(MouseDownEvent e)
	{
		//IL_0001: Unknown result type (might be due to invalid IL or missing references)
		//IL_0021: Unknown result type (might be due to invalid IL or missing references)
		//IL_0034: Unknown result type (might be due to invalid IL or missing references)
		if ((int)((MouseButtonEvent)e).Button != 0 || (!IsOpen && !SettingsOpen))
		{
			return false;
		}
		if (((Drawable)panel).ReceivePositionalInputAt(((UIEvent)e).ScreenSpaceMousePosition) || ((Drawable)tab).ReceivePositionalInputAt(((UIEvent)e).ScreenSpaceMousePosition))
		{
			return false;
		}
		SwaetLog.Log("点击侧边栏外部（事件）→ 收起");
		Close();
		return true;
	}

	public void Toggle()
	{
		if (IsOpen)
		{
			Close();
		}
		else
		{
			Open();
		}
	}

	public void Open()
	{
		//IL_0019: Unknown result type (might be due to invalid IL or missing references)
		//IL_001f: Invalid comparison between Unknown and I4
		if (IsOpen)
		{
			return;
		}
		SettingsOverlay val = nativeSettings;
		if (val != null && (int)((VisibilityContainer)val).State.Value == 1)
		{
			if (nativeOpenPending)
			{
				return;
			}
			nativeOpenPending = true;
			((Drawable)nativeSettings).Hide();
			this.Scheduler.AddDelayed((Action)(() =>
			{
				//IL_0012: Unknown result type (might be due to invalid IL or missing references)
				//IL_0018: Invalid comparison between Unknown and I4
				nativeOpenPending = false;
				if ((int)((VisibilityContainer)nativeSettings).State.Value != 1)
				{
					openNow();
				}
			}), 260.0, false);
		}
		else
		{
			openNow();
		}
	}

	private void openNow()
	{
		//IL_0019: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ad: Unknown result type (might be due to invalid IL or missing references)
		//IL_00dd: Unknown result type (might be due to invalid IL or missing references)
		if (IsOpen)
		{
			return;
		}
		IsOpen = true;
		layoutDirty = true;
		openedAt = this.Time.Current;
		ignoreEscapeUntilRelease = true;
		((Drawable)inputShield).Alpha = 1f;
		((Drawable)inputShield).Show();
		applyFullscreenChrome(instant: true);
		updateLayout(instant: true);
		if (portraitOverlay != null)
		{
			portraitOverlay.TickPortraitState();
			applyPortrait(portraitOverlay.CurrentTextureName);
		}
		((Drawable)panel).Position = new Vector2(config.SidebarDockedRight ? this.DrawWidth : (0f - ((Drawable)panel).DrawWidth), 0f);
		((Drawable)panel).Show();
		((Drawable)panel).Alpha = 0.01f;
		((Drawable)panel).Scale = new Vector2(0.985f);
		TransformableExtensions.MoveToX<Container>(panel, panelPosition.X, 380.0, (Easing)13);
		TransformableExtensions.FadeTo<Container>(panel, 1f, 260.0, (Easing)13);
		TransformableExtensions.ScaleTo<Container>(panel, 1f, 380.0, (Easing)13);
		SwaetPlugin.Instance.PetOverlay?.SetSidebarOpen(open: true);
		updateTabChevron();
		updateTab(instant: false);
		RefreshConversation();
		this.Scheduler.AddDelayed((Action)(() =>
		{
			SwaetMusicPlayer swaetMusicPlayer = musicPlayer;
			if (swaetMusicPlayer == null || !swaetMusicPlayer.IsOpen)
			{
				input.FocusInput();
			}
		}), 420.0, false);
		this.Scheduler.AddDelayed((Action)(() =>
		{
			if (IsOpen && !historyOpen)
			{
				RefreshConversation();
			}
		}), 800.0, false);
		SwaetLog.Log("侧边栏：展开（自由立绘 / 气泡已收起）");
	}

	public void Close()
	{
		//IL_0094: Unknown result type (might be due to invalid IL or missing references)
		//IL_009a: Invalid comparison between Unknown and I4
		//IL_0073: Unknown result type (might be due to invalid IL or missing references)
		if (!IsOpen && !SettingsOpen)
		{
			return;
		}
		CloseSettings(instant: true);
		messageMenu?.Close();
		ClearQuote(refreshLayout: false);
		musicPlayer?.Close(instant: true);
		if (musicDisc != null)
		{
			musicDisc.Active = false;
		}
		if (fullscreen)
		{
			fullscreen = false;
			if (fullscreenButton != null)
			{
				fullscreenButton.Icon = OsuIcon.ExpandA;
			}
		}
		IsOpen = false;
		SettingsOverlay val = nativeSettings;
		if (val == null || (int)((VisibilityContainer)val).State.Value != 1)
		{
			((Drawable)tab).Show();
			TransformableExtensions.FadeTo<Container>(tab, 1f, 180.0, (Easing)13);
		}
		this.Scheduler.AddDelayed((Action)(() =>
		{
			if (!IsOpen)
			{
				((Drawable)inputShield).Hide();
				((Drawable)inputShield).Alpha = 0f;
			}
		}), 320.0, false);
		TransformableExtensions.MoveToX<Container>(panel, config.SidebarDockedRight ? (this.DrawWidth + 10f) : (0f - ((Drawable)panel).DrawWidth - 10f), 300.0, (Easing)13);
		TransformableExtensions.FadeOut<Container>(panel, 230.0, (Easing)13);
		updateTabChevron();
		updateTab(instant: false);
		this.Scheduler.AddDelayed((Action)(() =>
		{
			if (!IsOpen)
			{
				SwaetPlugin.Instance.PetOverlay?.SetSidebarOpen(open: false);
			}
		}), 310.0, false);
		input?.UnfocusInput();
		settingsSidebar?.UnfocusAll();
		try
		{
			InputManager containingInputManager = this.GetContainingInputManager();
			if (((containingInputManager != null) ? containingInputManager.FocusedDrawable : null) is SwaetSelectableText)
			{
				IFocusManager containingFocusManager = this.GetContainingFocusManager();
				if (containingFocusManager != null)
				{
					containingFocusManager.ChangeFocus((Drawable)null);
				}
			}
		}
		catch (Exception e)
		{
			SwaetLog.Warn(e, "关闭侧边栏时释放文字选择焦点失败（已忽略）");
		}
		resetAvatarStroke();
		SwaetLog.Log("侧边栏：收起（自由立绘 / 气泡恢复）");
	}

	private void forceClose()
	{
		//IL_0083: Unknown result type (might be due to invalid IL or missing references)
		//IL_0089: Invalid comparison between Unknown and I4
		//IL_0069: Unknown result type (might be due to invalid IL or missing references)
		//IL_012d: Unknown result type (might be due to invalid IL or missing references)
		IsOpen = false;
		SettingsOpen = false;
		messageMenu?.Close();
		ClearQuote(refreshLayout: false);
		musicPlayer?.Close(instant: true);
		if (musicDisc != null)
		{
			musicDisc.Active = false;
		}
		if (fullscreen)
		{
			fullscreen = false;
			if (fullscreenButton != null)
			{
				fullscreenButton.Icon = OsuIcon.ExpandA;
			}
		}
		SettingsOverlay val = nativeSettings;
		if (val == null || (int)((VisibilityContainer)val).State.Value != 1)
		{
			((Drawable)tab).Show();
			TransformableExtensions.FadeTo<Container>(tab, 1f, 180.0, (Easing)13);
		}
		if (settingsSidebar != null)
		{
			((Drawable)settingsSidebar).Hide();
		}
		((Drawable)panel).Alpha = 0f;
		((Drawable)inputShield).Hide();
		((Drawable)inputShield).Alpha = 0f;
		((Drawable)panel).Position = new Vector2(config.SidebarDockedRight ? (this.DrawWidth + 10f) : (0f - ((Drawable)panel).DrawWidth - 10f), 0f);
		SwaetPlugin.Instance.PetOverlay?.SetSidebarOpen(open: false);
		updateTabChevron();
		updateTab(instant: true);
		input?.UnfocusInput();
	}

	public void OpenSettings(SwaetSettingsCategory category = SwaetSettingsCategory.Pet)
	{
		//IL_004a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0050: Invalid comparison between Unknown and I4
		musicPlayer?.Close(instant: true);
		if (musicDisc != null)
		{
			musicDisc.Active = false;
		}
		SettingsOverlay val = nativeSettings;
		if (val != null && (int)((VisibilityContainer)val).State.Value == 1)
		{
			((Drawable)nativeSettings).Hide();
			this.Scheduler.AddDelayed((Action)(() =>
			{
				OpenSettings(category);
			}), 260.0, false);
			return;
		}
		if (!IsOpen)
		{
			Open();
		}
		if (!IsOpen)
		{
			return;
		}
		layoutDirty = true;
		updateLayout(instant: true);
		settingsSidebar.SelectCategory(category);
		SwaetSettingsUi.RefreshAll();
		float x = panelPosition.X;
		if (!SettingsOpen)
		{
			SettingsOpen = true;
			((Drawable)settingsSidebar).Show();
			((Drawable)settingsSidebar).Alpha = 0f;
			((Drawable)settingsSidebar).X = x + (float)(config.SidebarDockedRight ? (-40) : 40);
			TransformableExtensions.MoveToX<SwaetSettingsSidebar>(settingsSidebar, x, 340.0, (Easing)13);
			TransformableExtensions.FadeTo<SwaetSettingsSidebar>(settingsSidebar, 1f, 260.0, (Easing)13);
			this.Scheduler.AddDelayed((Action)(() =>
			{
				settingsSidebar.FocusForEscape();
			}), 360.0, false);
			TransformableExtensions.FadeTo<Container>(panel, 0.35f, 240.0, (Easing)13);
			SwaetLog.Log($"侧边栏：设置展开（{category}，覆盖主面板）");
		}
		else
		{
			((Drawable)settingsSidebar).Show();
			((Drawable)settingsSidebar).Alpha = 1f;
			((Drawable)settingsSidebar).X = x;
		}
	}

	public void CloseSettings(bool instant = false)
	{
		if (!SettingsOpen)
		{
			return;
		}
		SettingsOpen = false;
		TransformableExtensions.FadeTo<Container>(panel, 1f, 220.0, (Easing)13);
		settingsSidebar.UnfocusAll();
		if (instant)
		{
			((Drawable)settingsSidebar).Hide();
		}
		else
		{
			float num = panelPosition.X + (float)(config.SidebarDockedRight ? (-40) : 40);
			TransformableExtensions.MoveToX<SwaetSettingsSidebar>(settingsSidebar, num, 220.0, (Easing)13);
			TransformableExtensions.FadeOut<SwaetSettingsSidebar>(settingsSidebar, 180.0, (Easing)13);
			this.Scheduler.AddDelayed((Action)(() =>
			{
				((Drawable)settingsSidebar).Hide();
			}), 220.0, false);
		}
		SwaetLog.Log("侧边栏：设置收起");
	}

	public void ApplyConfig()
	{
		//IL_0054: Unknown result type (might be due to invalid IL or missing references)
		layoutDirty = true;
		if (this.DrawWidth > 1f && this.DrawHeight > 1f)
		{
			updateLayout(instant: false);
		}
		if (petSprite != null)
		{
			((Drawable)petSprite).Scale = new Vector2(config.PetFlipHorizontal ? (-1f) : 1f, 1f);
		}
		updateTabChevron();
		updateTab(instant: false);
	}

	public void RefreshConversation()
	{
		if (chatFlow == null)
		{
			return;
		}
		((Container<Drawable>)(object)chatFlow).Clear();
		hasLastMessage = false;
		SwaetMemory memory = SwaetPlugin.Instance.Memory;
		List<ChatMessage> list = memory?.Transcript;
		List<ChatMessage> list2 = ((list != null && list.Count > 0) ? list : memory?.History);
		if (list2 == null || list2.Count == 0)
		{
			TransformableExtensions.FadeTo<Container>(emptyState, 1f, 220.0, (Easing)13);
			return;
		}
		TransformableExtensions.FadeTo<Container>(emptyState, 0f, 160.0, (Easing)13);
		bool flag = false;
		foreach (ChatMessage item in from m in list2.Skip(Math.Max(0, list2.Count - 160))
			where !m.IsUser || !m.IsScene
			select m)
		{
			addMessage(item.Content, item.IsUser, item.IsScene, item);
			flag = true;
		}
		if (!flag)
		{
			TransformableExtensions.FadeTo<Container>(emptyState, 1f, 220.0, (Easing)13);
		}
		this.Scheduler.AddDelayed((Action)(() =>
		{
			((ScrollContainer<Drawable>)(object)chatScroll)?.ScrollToEnd(true, false);
		}), 60.0, false);
	}

	public void OnSwaetSaid(string text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return;
		}
		this.Scheduler.AddDelayed((Action)(() =>
		{
			if (IsOpen)
			{
				if (historyOpen)
				{
					toggleHistory();
				}
				ChatMessage source = SwaetPlugin.Instance.Memory?.Transcript.LastOrDefault((ChatMessage m) => !m.IsUser && string.Equals(m.Content, text, StringComparison.Ordinal));
				addMessage(text, user: false, scene: false, source);
				clearThinking();
				this.Scheduler.AddDelayed((Action)RefreshHistoryIfOpen, 120.0, false);
			}
		}), 30.0, false);
		SwaetSaid?.Invoke(text);
	}

	private void RefreshHistoryIfOpen()
	{
		if (historyOpen)
		{
			buildHistory();
		}
	}

	private void addMessage(string text, bool user, bool scene, ChatMessage? source = null)
	{
		//IL_0116: Unknown result type (might be due to invalid IL or missing references)
		//IL_012f: Expected Obj, but got Unknown
		//IL_013e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0148: Expected Obj, but got Unknown
		if (!string.IsNullOrWhiteSpace(text))
		{
			float val = Math.Max(180f, ((((Drawable)chatScroll).DrawWidth > 2f) ? ((Drawable)chatScroll).DrawWidth : ((Drawable)body).DrawWidth) - 64f);
			float num = 34f;
			foreach (char c in text)
			{
				num += ((c < '\u0080') ? 7.8f : 14.2f);
			}
			float width = Math.Min(val, Math.Max(110f, num));
			bool showName = !hasLastMessage || lastMessageWasUser != user;
			SwaetChatBubble swaetChatBubble = new SwaetChatBubble(text, user, scene, width, showName);
			hasLastMessage = true;
			lastMessageWasUser = user;
			if (source == null)
			{
				source = new ChatMessage(user ? "user" : "assistant", text, "", scene ? "scene" : "chat")
				{
					AtMs = DateTimeOffset.Now.ToUnixTimeMilliseconds()
				};
			}
			SwaetChatRow swaetChatRow = new SwaetChatRow((Drawable)swaetChatBubble, user, source, openMessageMenu);
			((Container<Drawable>)(object)chatFlow).Add((Drawable)swaetChatRow);
			TransformableExtensions.FadeTo<Container>(emptyState, 0f, 120.0, (Easing)13);
			while (((Container<Drawable>)(object)chatFlow).Children.Count > 180)
			{
				Drawable val2 = ((Container<Drawable>)(object)chatFlow).Children[0];
				((Container<Drawable>)(object)chatFlow).Remove(val2, true);
			}
			this.Scheduler.AddDelayed((Action)(() =>
			{
				((ScrollContainer<Drawable>)(object)chatScroll)?.ScrollToEnd(true, false);
			}), 40.0, false);
		}
	}

	private void send(string text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return;
		}
		string message = text.Trim();
		ChatMessage chatMessage = quotedMessage;
		((TextBox)input).Text = "";
		setThinking();
		ChatMessage source = null;
		List<ChatMessage> list = SwaetPlugin.Instance.Memory?.Transcript;
		int num = list?.Count ?? 0;
		try
		{
			SwaetPlugin.Instance.Brain?.Chat(message, dryRun: false, null, chatMessage);
			source = ((list != null && list.Count > num) ? list[num] : list?.LastOrDefault((ChatMessage m) => m.IsUser && !m.IsScene && string.Equals(m.Content, message, StringComparison.Ordinal)));
		}
		catch (Exception e)
		{
			SwaetLog.Error(e, "侧边栏发送对话失败（已忽略）");
			clearThinking();
		}
		addMessage(message, user: true, scene: false, source);
		if (chatMessage != null)
		{
			ClearQuote();
		}
	}

	private void setThinking()
	{
		//IL_0002: Unknown result type (might be due to invalid IL or missing references)
		thinkingUntil = this.Time.Current + 45000.0;
	}

	private void clearThinking()
	{
		thinkingUntil = 0.0;
	}

	private void openMessageMenu(ChatMessage message, Vector2 screenSpacePosition)
	{
		//IL_0006: Unknown result type (might be due to invalid IL or missing references)
		messageMenu.ShowAt(screenSpacePosition, message, RecallMessage, BeginQuote);
	}

	private void RecallMessage(ChatMessage message)
	{
		bool flag = SwaetPlugin.Instance.Memory?.RollbackTo(message) ?? false;
		if (!flag && !removeRowsFrom(message))
		{
			SwaetLog.Warn("撤回失败：这条消息已经不在当前记忆里");
			return;
		}
		SwaetPlugin.Instance.Brain?.CancelPending();
		SwaetContext.Reset();
		SwaetContinuity.Reset();
		clearThinking();
		ClearQuote();
		if (flag)
		{
			RefreshConversation();
		}
		else if (((Container<Drawable>)(object)chatFlow).Children.Count == 0)
		{
			TransformableExtensions.FadeTo<Container>(emptyState, 1f, 180.0, (Easing)13);
		}
		if (historyOpen)
		{
			buildHistory();
		}
		SwaetLog.Log(flag ? "撤回完成：这条及之后的历史已删除，下一条会从回退点重新接" : "撤回完成：这条没有进过记忆，已从界面移除");
	}

	private bool removeRowsFrom(ChatMessage message)
	{
		//IL_0065: Unknown result type (might be due to invalid IL or missing references)
		//IL_0070: Expected Obj, but got Unknown
		List<SwaetChatRow> list = ((Container<Drawable>)(object)chatFlow).Children.OfType<SwaetChatRow>().ToList();
		int num = list.FindIndex((SwaetChatRow r) => r.Message == message);
		if (num < 0)
		{
			return false;
		}
		for (int num2 = list.Count - 1; num2 >= num; num2--)
		{
			((Container<Drawable>)(object)chatFlow).Remove((Drawable)list[num2], true);
		}
		this.Scheduler.AddDelayed((Action)(() =>
		{
			((ScrollContainer<Drawable>)(object)chatScroll)?.ScrollToEnd(true, false);
		}), 40.0, false);
		return true;
	}

	private void BeginQuote(ChatMessage message)
	{
		//IL_0070: Unknown result type (might be due to invalid IL or missing references)
		if (message != null && !string.IsNullOrWhiteSpace(message.Content))
		{
			quotedMessage = message;
			string text = message.Content.Replace('\n', ' ').Trim();
			if (text.Length > 28)
			{
				text = text.Substring(0, 28) + "…";
			}
			((SpriteText)quoteBarText).Text = (LocalisableString)((message.IsUser ? "引用你的话：" : "引用她的话：") + text);
			((Drawable)quoteBar).Show();
			TransformableExtensions.FadeTo<Container>(quoteBar, 1f, 150.0, (Easing)13);
			layoutDirty = true;
			updateLayout(instant: false);
			this.Scheduler.AddDelayed((Action)(() =>
			{
				((ScrollContainer<Drawable>)(object)chatScroll)?.ScrollToEnd(true, false);
			}), 40.0, false);
			input.FocusInput();
			SwaetLog.Log("引用：下一句会围绕「" + text + "」回答");
		}
	}

	private void CancelQuote()
	{
		SwaetLog.Log("取消引用");
		ClearQuote();
		input.FocusInput();
	}

	private void ClearQuote(bool refreshLayout = true)
	{
		bool flag = quotedMessage != null;
		quotedMessage = null;
		if (quoteBar == null)
		{
			return;
		}
		TransformableExtensions.FadeOut<Container>(quoteBar, 120.0, (Easing)13);
		this.Scheduler.AddDelayed((Action)(() =>
		{
			if (quotedMessage == null)
			{
				((Drawable)quoteBar).Hide();
			}
		}), 140.0, false);
		if (flag & refreshLayout)
		{
			layoutDirty = true;
			updateLayout(instant: false);
			this.Scheduler.AddDelayed((Action)(() =>
			{
				((ScrollContainer<Drawable>)(object)chatScroll)?.ScrollToEnd(true, false);
			}), 40.0, false);
		}
	}

	public void FocusInput()
	{
		if (IsOpen)
		{
			input.FocusInput();
		}
	}

	public void Unfocus()
	{
		input?.UnfocusInput();
	}

	private void toggleHistory()
	{
		//IL_00ff: Unknown result type (might be due to invalid IL or missing references)
		//IL_0094: Unknown result type (might be due to invalid IL or missing references)
		if (!historyOpen)
		{
			musicPlayer?.Close(instant: true);
			if (musicDisc != null)
			{
				musicDisc.Active = false;
			}
		}
		historyOpen = !historyOpen;
		if (historyOpen)
		{
			buildHistory();
			((Drawable)historyView).Show();
			TransformableExtensions.FadeTo<Container>(historyView, 1f, 180.0, (Easing)13);
			TransformableExtensions.FadeTo<OsuScrollContainer>(chatScroll, 0f, 160.0, (Easing)13);
			historyButton.Icon = OsuIcon.LeftCircle;
			this.Scheduler.AddDelayed((Action)(() =>
			{
				((ScrollContainer<Drawable>)(object)historyScroll)?.ScrollToEnd(true, false);
			}), 60.0, false);
			return;
		}
		TransformableExtensions.FadeTo<Container>(historyView, 0f, 160.0, (Easing)13);
		TransformableExtensions.FadeTo<OsuScrollContainer>(chatScroll, 1f, 180.0, (Easing)13);
		historyButton.Icon = OsuIcon.Clock;
		this.Scheduler.AddDelayed((Action)(() =>
		{
			if (!historyOpen)
			{
				((Drawable)historyView).Hide();
			}
		}), 180.0, false);
	}

	private void buildHistory()
	{
		//IL_0064: Unknown result type (might be due to invalid IL or missing references)
		//IL_0078: Unknown result type (might be due to invalid IL or missing references)
		//IL_0082: Expected Obj, but got Unknown
		//IL_00e9: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ce: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ee: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f8: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ff: Expected Obj, but got Unknown
		//IL_0132: Unknown result type (might be due to invalid IL or missing references)
		//IL_014b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0150: Unknown result type (might be due to invalid IL or missing references)
		//IL_0164: Unknown result type (might be due to invalid IL or missing references)
		//IL_016e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0179: Unknown result type (might be due to invalid IL or missing references)
		//IL_0183: Unknown result type (might be due to invalid IL or missing references)
		//IL_0194: Unknown result type (might be due to invalid IL or missing references)
		//IL_018d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0199: Unknown result type (might be due to invalid IL or missing references)
		//IL_01a4: Expected Obj, but got Unknown
		//IL_01c5: Unknown result type (might be due to invalid IL or missing references)
		//IL_01ca: Unknown result type (might be due to invalid IL or missing references)
		//IL_01d1: Unknown result type (might be due to invalid IL or missing references)
		//IL_01d8: Unknown result type (might be due to invalid IL or missing references)
		//IL_01e0: Unknown result type (might be due to invalid IL or missing references)
		//IL_01ea: Unknown result type (might be due to invalid IL or missing references)
		//IL_01eb: Unknown result type (might be due to invalid IL or missing references)
		//IL_01ed: Unknown result type (might be due to invalid IL or missing references)
		//IL_01f8: Expected Obj, but got Unknown
		//IL_0206: Unknown result type (might be due to invalid IL or missing references)
		//IL_0210: Expected Obj, but got Unknown
		((Container<Drawable>)(object)historyFlow).Clear();
		SwaetMemory memory = SwaetPlugin.Instance.Memory;
		List<ChatMessage> list = memory?.Transcript;
		List<ChatMessage> list2 = ((list != null && list.Count > 0) ? list : memory?.History);
		if (list2 == null || list2.Count == 0)
		{
			((Container<Drawable>)(object)historyFlow).Add((Drawable)SwaetTheme.Label("还没有说过话。", 12f, SwaetTheme.TextFaint, (FontWeight)500));
			return;
		}
		foreach (ChatMessage item in list2.Skip(Math.Max(0, list2.Count - 200)))
		{
			string text = (item.IsUser ? "你" : "她");
			Color4 val = (Color4)(item.IsUser ? new Color4(byte.MaxValue, (byte)172, (byte)208, byte.MaxValue) : SwaetTheme.TextMuted);
			FillFlowContainer val2 = historyFlow;
			FillFlowContainer val3 = new FillFlowContainer();
			((Drawable)val3).RelativeSizeAxes = (Axes)1;
			((Container<Drawable>)(object)val3).AutoSizeAxes = (Axes)2;
			((FillFlowContainer<Drawable>)(object)val3).Direction = (FillDirection)2;
			((FillFlowContainer<Drawable>)(object)val3).Spacing = new Vector2(0f, 2f);
			((Container<Drawable>)(object)val3).Children = new Drawable[2]
			{
				(Drawable)new OsuSpriteText
				{
					Text = (LocalisableString)(text + "  ·  " + SwaetMemory.RelativeLabel(item)),
					Font = SwaetTheme.Chinese(10.5f, (FontWeight)600),
					Colour = (ColourInfo)(item.IsUser ? SwaetTheme.PinkSoft : SwaetTheme.TextFaint)
				},
				(Drawable)new TextFlowContainer((Action<SpriteText>)((SpriteText t) =>
				{
					//IL_000b: Unknown result type (might be due to invalid IL or missing references)
					t.Font = SwaetTheme.Chinese(12.5f, (FontWeight)500);
				}))
				{
					RelativeSizeAxes = (Axes)1,
					AutoSizeAxes = (Axes)2,
					Text = (LocalisableString)(item.Content),
					Colour = (ColourInfo)(val)
				}
			};
			((Container<Drawable>)(object)val2).Add((Drawable)val3);
		}
	}

	public override void RegisterForDependencyActivation(IDependencyActivatorRegistry registry)
	{
		//IL_0039: Unknown result type (might be due to invalid IL or missing references)
		//IL_003e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0044: Expected Obj, but got Unknown
		if (registry.IsRegistered(typeof(SwaetSidebar)))
		{
			return;
		}
		base.RegisterForDependencyActivation(registry);
		Type? typeFromHandle = typeof(SwaetSidebar);
		InjectDependencyDelegate val = GeneratedClosure2.__9__180_0;
		if (val == null)
		{
			InjectDependencyDelegate val2 = (object t, IReadOnlyDependencyContainer d) =>
			{
				((SwaetSidebar)t).nativeSettings = SourceGeneratorUtils.GetDependency<SettingsOverlay>(d, typeof(SwaetSidebar), (string)null, (Type)null, true, true);
				((SwaetSidebar)t).renderer = SourceGeneratorUtils.GetDependency<IRenderer>(d, typeof(SwaetSidebar), (string)null, (Type)null, false, true);
				((SwaetSidebar)t).load();
			};
			GeneratedClosure2.__9__180_0 = val2;
			val = val2;
		}
		registry.Register(typeFromHandle, val, (CacheDependencyDelegate)null);
	}
}
