package io.github.hardwarebenchmark.java.ios.ui;

import org.robovm.apple.coregraphics.CGRect;
import org.robovm.apple.foundation.NSURL;
import org.robovm.apple.uikit.NSDirectionalEdgeInsets;
import org.robovm.apple.uikit.NSLayoutConstraint;
import org.robovm.apple.uikit.UIActivityViewController;
import org.robovm.apple.uikit.UIButton;
import org.robovm.apple.uikit.UIButtonConfiguration;
import org.robovm.apple.uikit.UIColor;
import org.robovm.apple.uikit.UIFont;
import org.robovm.apple.uikit.UIFontTextStyle;
import org.robovm.apple.uikit.UILabel;
import org.robovm.apple.uikit.UILayoutConstraintAxis;
import org.robovm.apple.uikit.UIPopoverPresentationController;
import org.robovm.apple.uikit.UISwitch;
import org.robovm.apple.uikit.UIStackView;
import org.robovm.apple.uikit.UIStackViewAlignment;
import org.robovm.apple.uikit.UIView;
import org.robovm.apple.uikit.UIViewController;

import java.io.File;
import java.util.Collections;

/** Small UIKit builders shared by the screens: labels that follow Dynamic Type, cards, rows and the share sheet. */
final class Views {
    /** Orange as the other apps use for warnings; readable in light and dark mode. */
    static final UIColor WARNING = UIColor.systemOrange();

    private Views() {
    }

    static UILabel label(String text, UIFontTextStyle style, UIColor color) {
        UILabel label = new UILabel();
        label.setText(text);
        label.setFont(UIFont.getPreferredFont(style));
        label.setAdjustsFontForContentSizeCategory(true);
        label.setTextColor(color);
        label.setNumberOfLines(0);
        return label;
    }

    static UILabel body(String text) {
        return label(text, UIFontTextStyle.Body, UIColor.label());
    }

    static UILabel caption(String text) {
        return label(text, UIFontTextStyle.Footnote, UIColor.secondaryLabel());
    }

    /** A section title above a card. */
    static UILabel header(String text) {
        return label(text, UIFontTextStyle.Title3, UIColor.label());
    }

    static UIStackView vertical(double spacing) {
        UIStackView stack = new UIStackView();
        stack.setAxis(UILayoutConstraintAxis.Vertical);
        stack.setSpacing(spacing);
        stack.setAlignment(UIStackViewAlignment.Fill);
        return stack;
    }

    static UIStackView horizontal(double spacing) {
        UIStackView stack = new UIStackView();
        stack.setAxis(UILayoutConstraintAxis.Horizontal);
        stack.setSpacing(spacing);
        stack.setAlignment(UIStackViewAlignment.Center);
        return stack;
    }

    /** A rounded group on the grouped background, as the inset-grouped lists of iOS. */
    static UIStackView card(double spacing) {
        UIStackView card = vertical(spacing);
        card.setBackgroundColor(UIColor.secondarySystemGroupedBackground());
        card.getLayer().setCornerRadius(12);
        card.setLayoutMarginsRelativeArrangement(true);
        card.setDirectionalLayoutMargins(new NSDirectionalEdgeInsets(12, 16, 12, 16));
        return card;
    }

    /** A title with a switch at the trailing edge. */
    static UIStackView switchRow(String title, UISwitch control) {
        UIStackView row = horizontal(12);
        UILabel label = body(title);
        row.addArrangedSubview(label);
        row.addArrangedSubview(control);
        // The label takes the free width; the switch keeps its own size.
        label.setContentHuggingPriority(1, UILayoutConstraintAxis.Horizontal);
        control.setContentCompressionResistancePriority(1000, UILayoutConstraintAxis.Horizontal);
        return row;
    }

    /** A name with its value at the trailing edge (the scores). */
    static UIStackView valueRow(String name, String value, UIFontTextStyle style, boolean bold) {
        UIStackView row = horizontal(12);
        row.setAlignment(UIStackViewAlignment.FirstBaseline);
        UILabel label = label(name, bold ? UIFontTextStyle.Headline : style, UIColor.label());
        UILabel number = label(value, bold ? UIFontTextStyle.Title2 : UIFontTextStyle.Headline, UIColor.label());
        number.setNumberOfLines(1);
        row.addArrangedSubview(label);
        row.addArrangedSubview(number);
        label.setContentHuggingPriority(1, UILayoutConstraintAxis.Horizontal);
        number.setContentCompressionResistancePriority(1000, UILayoutConstraintAxis.Horizontal);
        return row;
    }

    static UIButton button(String title, UIButtonConfiguration configuration, Runnable action) {
        configuration.setTitle(title);
        UIButton button = new UIButton(configuration, null);
        button.addOnTouchUpInsideListener((control, event) -> action.run());
        return button;
    }

    static void setTitle(UIButton button, String title) {
        UIButtonConfiguration configuration = button.getConfiguration();
        if (configuration != null) {
            configuration.setTitle(title);
            button.setConfiguration(configuration);
        }
    }

    /** Removes every arranged view of a stack (from the stack and from the view hierarchy). */
    static void clear(UIStackView stack) {
        for (UIView view : stack.getArrangedSubviews()) {
            stack.removeArrangedSubview(view);
            view.removeFromSuperview();
        }
    }

    static void activate(NSLayoutConstraint... constraints) {
        for (NSLayoutConstraint constraint : constraints) {
            constraint.setActive(true);
        }
    }

    static NSLayoutConstraint withPriority(NSLayoutConstraint constraint, float priority) {
        constraint.setPriority(priority);
        return constraint;
    }

    /**
     * The share sheet for a report file: AirDrop, Mail, Messages, "Save to Files"... On iPad it is a popover from
     * the view that opened it.
     */
    static void share(UIViewController presenter, File report, UIView sourceView) {
        UIActivityViewController sheet = new UIActivityViewController(Collections.singletonList(new NSURL(report)), null);
        UIPopoverPresentationController popover = sheet.getPopoverPresentationController();
        if (popover != null) {
            UIView source = sourceView != null ? sourceView : presenter.getView();
            CGRect bounds = source.getBounds();
            popover.setSourceView(source);
            popover.setSourceRect(bounds);
        }
        presenter.presentViewController(sheet, true, null);
    }
}
