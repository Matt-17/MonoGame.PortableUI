using Microsoft.VisualStudio.TestTools.UnitTesting;
using MonoGame.PortableUI.Common;
using MonoGame.PortableUI.Controls;
using MonoGame.PortableUI.Text;

namespace MonoGame.PortableUI.Tests
{
    [TestClass]
    public class LayoutRegressionTests
    {
        [TestMethod]
        public void Grid_auto_row_sizes_to_a_child_added_through_children_add()
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var child = new Border { Width = 40, Height = 30 };
            Grid.SetRow(child, 1);
            grid.Children.Add(child);

            grid.UpdateLayout(new Rect(0, 0, 200, 200));

            Assert.AreEqual(1, Grid.GetRowSpan(child));
            Assert.AreEqual(30, child.BoundingRect.Height, 0.001f);
        }

        [TestMethod]
        public void A_fixed_size_icon_sits_in_the_middle_of_its_button()
        {
            var icon = new Border { Width = 24, Height = 24 };
            var button = new Button { Width = 56, Height = 56, Padding = new Thickness(0), Content = icon, UseThemeStyle = false };

            button.UpdateLayout(new Rect(0, 0, 56, 56));

            Assert.AreEqual(16, icon.BoundingRect.Left, 0.001f);
            Assert.AreEqual(16, icon.BoundingRect.Top, 0.001f);
            Assert.AreEqual(24, icon.BoundingRect.Width, 0.001f);
        }

        [TestMethod]
        public void A_fixed_size_icon_is_centred_at_its_constrained_size()
        {
            var icon = new Border { Width = 24, Height = 24, MinWidth = 32 };
            var button = new Button { Width = 56, Height = 56, Padding = new Thickness(0), Content = icon, UseThemeStyle = false };

            button.UpdateLayout(new Rect(0, 0, 56, 56));

            Assert.AreEqual(12, icon.BoundingRect.Left, 0.001f);
            Assert.AreEqual(32, icon.BoundingRect.Width, 0.001f);
        }

        [TestMethod]
        public void Stretched_button_content_still_fills_it()
        {
            var content = new Border();
            var button = new Button { Width = 56, Height = 56, Padding = new Thickness(0), Content = content, UseThemeStyle = false };

            button.UpdateLayout(new Rect(0, 0, 56, 56));

            Assert.AreEqual(56, content.BoundingRect.Width, 0.001f);
        }

        [TestMethod]
        public void Auto_sized_tab_control_keeps_its_margin()
        {
            var tabs = new TabControl { Margin = new Thickness(10) };

            var size = tabs.MeasureLayout();

            Assert.AreEqual(tabs.HeaderHeight + 20, size.Height, 0.001f);
            Assert.AreEqual(20, size.Width, 0.001f);
        }

        [TestMethod]
        public void Check_box_fixed_size_is_not_grown_by_padding()
        {
            var checkBox = new CheckBox { Width = 100, Height = 30, Padding = new Thickness(10) };

            var size = checkBox.MeasureLayout();

            Assert.AreEqual(100, size.Width, 0.001f);
            Assert.AreEqual(30, size.Height, 0.001f);
        }

        [TestMethod]
        public void Swipe_presenter_auto_size_includes_padding()
        {
            var presenter = new SwipePresenter { Padding = new Thickness(5) };
            presenter.Children.Add(new Border { Width = 40, Height = 20 });

            var size = presenter.MeasureLayout();

            Assert.AreEqual(50, size.Width, 0.001f);
            Assert.AreEqual(30, size.Height, 0.001f);
        }

        [TestMethod]
        public void Content_control_min_width_is_a_lower_bound_not_an_addend()
        {
            var border = new Border { MinWidth = 100, MinHeight = 30, Content = new Border { Width = 50, Height = 20 } };

            var size = border.MeasureLayout();

            Assert.AreEqual(100, size.Width, 0.001f);
            Assert.AreEqual(30, size.Height, 0.001f);
        }

        [TestMethod]
        public void Stack_panel_constraints_bound_the_content_box_and_margin_is_added_after()
        {
            var minPanel = new StackPanel { MinHeight = 100 };
            minPanel.AddChild(new Border { Width = 40, Height = 60 });
            Assert.AreEqual(100, minPanel.MeasureLayout().Height, 0.001f);

            var maxPanel = new StackPanel { MaxWidth = 100, Margin = new Thickness(10) };
            maxPanel.AddChild(new Border { Width = 200, Height = 20 });
            var size = maxPanel.MeasureLayout();
            Assert.AreEqual(120, size.Width, 0.001f);
            Assert.AreEqual(40, size.Height, 0.001f);
        }

        [TestMethod]
        public void A_margin_comes_on_top_of_the_limits_when_arranged_too()
        {
            var inner = new Border { Width = 200, Height = 20, MaxWidth = 100, Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            var grid = new Grid();
            grid.AddChild(inner);

            grid.UpdateLayout(new Rect(0, 0, 300, 100));

            Assert.AreEqual(100, inner.ClippingRect.Width, 0.001f);
            Assert.AreEqual(10, inner.ClippingRect.Left, 0.001f);
        }

        [TestMethod]
        public void A_gone_control_takes_no_room_whatever_its_least_size_is()
        {
            var gone = new Border { MinWidth = 90, MinHeight = 40, IsGone = true };
            var next = new Border { Width = 50, Height = 20 };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.AddChild(gone);
            row.AddChild(next);

            row.UpdateLayout(new Rect(0, 0, 300, 100));

            Assert.AreEqual(0, gone.BoundingRect.Width, 0.001f);
            Assert.AreEqual(0, next.BoundingRect.Left, 0.001f);
        }

        [TestMethod]
        public void Grid_handles_auto_star_and_absolute_definitions()
        {
            var grid = new Grid
            {
                RowDefinitions =
                {
                    new RowDefinition { Height = GridLength.Auto },
                    new RowDefinition()
                },
                ColumnDefinitions =
                {
                    new ColumnDefinition { Width = new GridLength(80) },
                    new ColumnDefinition()
                }
            };
            var first = Text("first", 50, 20);
            var second = Text("second", 50, 40);
            grid.AddChild(first);
            grid.AddChild(second, row: 1, column: 1);

            grid.UpdateLayout(new Rect(0, 0, 280, 180));

            Assert.AreEqual(80, first.BoundingRect.Width);
            Assert.AreEqual(20, first.BoundingRect.Height);
            Assert.AreEqual(200, second.BoundingRect.Width);
            Assert.AreEqual(160, second.BoundingRect.Height);
        }

        [TestMethod]
        public void Grid_without_explicit_definitions_stretches_children_to_available_axis()
        {
            var screenGrid = new Grid
            {
                RowDefinitions =
                {
                    new RowDefinition()
                }
            };
            var contentGrid = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition { Width = new GridLength(320) },
                    new ColumnDefinition()
                }
            };
            var side = new Border();
            var main = new Border();
            contentGrid.AddChild(side);
            contentGrid.AddChild(main, column: 1);
            screenGrid.AddChild(contentGrid);

            screenGrid.UpdateLayout(new Rect(0, 0, 800, 480));

            Assert.AreEqual(800, contentGrid.BoundingRect.Width);
            Assert.AreEqual(480, contentGrid.BoundingRect.Height);
            Assert.AreEqual(320, side.BoundingRect.Width);
            Assert.AreEqual(480, side.BoundingRect.Height);
            Assert.AreEqual(480, main.BoundingRect.Width);
            Assert.AreEqual(480, main.BoundingRect.Height);
        }

        [TestMethod]
        public void Grid_auto_definitions_do_not_force_non_auto_tracks_for_spanning_children()
        {
            var grid = new Grid
            {
                RowDefinitions =
                {
                    new RowDefinition { Height = GridLength.Auto },
                    new RowDefinition(),
                    new RowDefinition { Height = new GridLength(40) }
                },
                ColumnDefinitions =
                {
                    new ColumnDefinition { Width = GridLength.Auto },
                    new ColumnDefinition(),
                    new ColumnDefinition { Width = new GridLength(260) }
                }
            };
            var auto = new FixedSizeControl(new Size(120, 42));
            var star = new FixedSizeControl(new Size(160, 42));
            var fixedSize = new FixedSizeControl(new Size(160, 42));
            var spanningPreview = new FixedSizeControl(new Size(900, 120));
            var spanningFooter = new FixedSizeControl(new Size(500, 20));
            grid.AddChild(auto);
            grid.AddChild(star, column: 1);
            grid.AddChild(fixedSize, column: 2);
            grid.AddChild(spanningPreview, row: 1, columnSpan: 3);
            grid.AddChild(spanningFooter, row: 2, columnSpan: 3);

            grid.UpdateLayout(new Rect(0, 0, 1000, 300));

            // Spans that include a star track leave the auto tracks alone — the star column
            // absorbs the leftover space, so the auto column stays at its own content width.
            Assert.AreEqual(120, auto.BoundingRect.Width);
            Assert.AreEqual(620, star.BoundingRect.Width);
            Assert.AreEqual(260, fixedSize.BoundingRect.Width);
            Assert.AreEqual(42, auto.BoundingRect.Height);
            Assert.AreEqual(218, spanningPreview.BoundingRect.Height);
            Assert.AreEqual(40, spanningFooter.BoundingRect.Height);
        }

        [TestMethod]
        public void Grid_auto_track_keeps_content_width_when_wide_child_spans_star_track()
        {
            // Regression: the demo Layout tab (Auto | star | 260) inflated the Auto column to
            // nearly twice its content width because a wide colSpan=3 preview dumped its
            // measure deficit into the Auto track.
            var grid = new Grid
            {
                RowDefinitions =
                {
                    new RowDefinition { Height = GridLength.Auto },
                    new RowDefinition()
                },
                ColumnDefinitions =
                {
                    new ColumnDefinition { Width = GridLength.Auto },
                    new ColumnDefinition(),
                    new ColumnDefinition { Width = new GridLength(260) }
                }
            };
            var tile = new FixedSizeControl(new Size(148, 60));
            var widePreview = new FixedSizeControl(new Size(700, 80));
            grid.AddChild(tile);
            grid.AddChild(widePreview, row: 1, columnSpan: 3);

            grid.UpdateLayout(new Rect(0, 0, 900, 400));

            Assert.AreEqual(148, tile.BoundingRect.Width);
        }

        [TestMethod]
        public void Grid_auto_columns_share_spanning_child_width()
        {
            var grid = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition { Width = GridLength.Auto },
                    new ColumnDefinition { Width = GridLength.Auto },
                    new ColumnDefinition { Width = new GridLength(100) }
                }
            };
            var first = new FixedSizeControl(new Size(1, 10));
            var second = new FixedSizeControl(new Size(1, 10));
            var fixedColumn = new FixedSizeControl(new Size(100, 10));
            var spanning = new FixedSizeControl(new Size(300, 10));
            grid.AddChild(first);
            grid.AddChild(second, column: 1);
            grid.AddChild(fixedColumn, column: 2);
            grid.AddChild(spanning, columnSpan: 2);

            grid.UpdateLayout(new Rect(0, 0, 400, 40));

            Assert.AreEqual(150, first.BoundingRect.Width);
            Assert.AreEqual(150, second.BoundingRect.Width);
            Assert.AreEqual(100, fixedColumn.BoundingRect.Width);
            Assert.AreEqual(300, spanning.BoundingRect.Width);
        }

        [TestMethod]
        public void Grid_auto_rows_share_spanning_child_height()
        {
            var grid = new Grid
            {
                RowDefinitions =
                {
                    new RowDefinition { Height = GridLength.Auto },
                    new RowDefinition { Height = GridLength.Auto },
                    new RowDefinition { Height = new GridLength(50) }
                }
            };
            var first = new FixedSizeControl(new Size(10, 1));
            var second = new FixedSizeControl(new Size(10, 1));
            var fixedRow = new FixedSizeControl(new Size(10, 50));
            var spanning = new FixedSizeControl(new Size(10, 120));
            grid.AddChild(first);
            grid.AddChild(second, row: 1);
            grid.AddChild(fixedRow, row: 2);
            grid.AddChild(spanning, rowSpan: 2);

            grid.UpdateLayout(new Rect(0, 0, 100, 170));

            Assert.AreEqual(60, first.BoundingRect.Height);
            Assert.AreEqual(60, second.BoundingRect.Height);
            Assert.AreEqual(50, fixedRow.BoundingRect.Height);
            Assert.AreEqual(120, spanning.BoundingRect.Height);
        }

        [TestMethod]
        public void Grid_reuses_track_measurements_within_layout_pass()
        {
            var grid = new Grid
            {
                RowDefinitions =
                {
                    new RowDefinition { Height = GridLength.Auto },
                    new RowDefinition { Height = GridLength.Auto }
                },
                ColumnDefinitions =
                {
                    new ColumnDefinition { Width = GridLength.Auto },
                    new ColumnDefinition { Width = GridLength.Auto }
                }
            };
            var single = new CountingFixedSizeControl(new Size(50, 20));
            var spanning = new CountingFixedSizeControl(new Size(120, 80));
            grid.AddChild(single);
            grid.AddChild(spanning, rowSpan: 2, columnSpan: 2);

            grid.UpdateLayout(new Rect(0, 0, 200, 120));

            // Measured once per pass: the grid's own measure and its arrange share the result.
            Assert.AreEqual(1, single.MeasureCount);
            Assert.AreEqual(1, spanning.MeasureCount);

            // A new pass on the root re-measures, so changes that never invalidated are picked up.
            grid.UpdateLayout(new Rect(0, 0, 200, 120));
            Assert.AreEqual(2, single.MeasureCount);
        }

        [TestMethod]
        public void Nested_layout_measures_each_control_once_per_pass()
        {
            var leaf = new CountingFixedSizeControl(new Size(20, 10));
            Control tree = leaf;
            for (var depth = 0; depth < 5; depth++)
            {
                var stack = new StackPanel();
                stack.AddChild(tree);
                tree = new Border { Padding = new Thickness(1), Content = stack };
            }

            tree.UpdateLayout(new Rect(0, 0, 400, 400));

            Assert.AreEqual(1, leaf.MeasureCount);
        }

        [TestMethod]
        public void Invalidating_a_child_remeasures_it_within_the_same_parent_pass()
        {
            var child = new Border { Width = 20, Height = 10 };
            var stack = new StackPanel();
            stack.AddChild(child);
            var root = new Border { Content = stack };
            root.UpdateLayout(new Rect(0, 0, 200, 200));

            // Re-arranging a non-root (as ScrollViewer does on scroll) keeps the pass, but the
            // invalidated child and its ancestors must not serve their stale cached size.
            child.Height = 30;
            stack.UpdateLayout(stack.BoundingRect);

            Assert.AreEqual(30, child.BoundingRect.Height, 0.001f);
        }

        [TestMethod]
        public void Content_control_measurement_includes_padding_and_margin()
        {
            var border = new Border
            {
                Margin = new Thickness(0, 0, 12, 0),
                Padding = new Thickness(12, 10, 14, 10),
                Content = new FixedSizeControl(new Size(100, 20))
            };

            var size = border.MeasureLayout();

            Assert.AreEqual(138, size.Width);
            Assert.AreEqual(40, size.Height);
        }

        [TestMethod]
        public void Fixed_height_content_control_preserves_margin_outside_clipping_rect()
        {
            var button = new Button
            {
                Text = "Comfortable density",
                Height = 38,
                Margin = new Thickness(0, 6, 12, 14)
            };

            button.UpdateLayout(new Rect(0, 0, 220, Size.Infinity));

            Assert.AreEqual(58, button.BoundingRect.Height);
            Assert.AreEqual(38, button.ClippingRect.Height);
        }

        [TestMethod]
        public void Empty_stack_panel_is_measurable()
        {
            var panel = new StackPanel();

            var size = panel.MeasureLayout();

            Assert.AreEqual(Size.Empty, size);
        }

        [TestMethod]
        public void Control_constraints_apply_to_derived_measurements()
        {
            var text = Text("short", 30, 12);
            text.MinWidth = 120;
            text.MaxHeight = 20;

            var size = text.MeasureLayout();

            Assert.AreEqual(120, size.Width);
            Assert.AreEqual(12, size.Height);
        }

        private static TextBlock Text(string value, float width, float height)
        {
            return new TextBlock
            {
                Text = value,
                TextMeasurer = new FixedTextMeasurer(width, height)
            };
        }

        private sealed class FixedTextMeasurer : ITextMeasurer
        {
            private readonly float _width;
            private readonly float _height;

            public FixedTextMeasurer(float width, float height)
            {
                _width = width;
                _height = height;
            }

            public Microsoft.Xna.Framework.Vector2 MeasureString(string text)
            {
                return new Microsoft.Xna.Framework.Vector2(_width, _height);
            }
        }

        private sealed class FixedSizeControl : Control
        {
            private readonly Size _size;

            public FixedSizeControl(Size size)
            {
                _size = size;
            }

            public override Size MeasureLayout()
            {
                return _size;
            }
        }

        private sealed class CountingFixedSizeControl : Control
        {
            private readonly Size _size;

            public CountingFixedSizeControl(Size size)
            {
                _size = size;
            }

            public int MeasureCount { get; private set; }

            public override Size MeasureLayout()
            {
                MeasureCount++;
                return _size;
            }
        }
    }
}
