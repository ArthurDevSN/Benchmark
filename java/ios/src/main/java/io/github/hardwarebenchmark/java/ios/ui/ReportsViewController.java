package io.github.hardwarebenchmark.java.ios.ui;

import io.github.hardwarebenchmark.java.ios.IosServices;
import io.github.hardwarebenchmark.java.ui.AppStrings;

import org.robovm.apple.foundation.NSIndexPath;
import org.robovm.apple.uikit.UIListContentConfiguration;
import org.robovm.apple.uikit.UITableView;
import org.robovm.apple.uikit.UITableViewCell;
import org.robovm.apple.uikit.UITableViewCellAccessoryType;
import org.robovm.apple.uikit.UITableViewCellStyle;
import org.robovm.apple.uikit.UITableViewController;
import org.robovm.apple.uikit.UITableViewStyle;

import java.io.File;
import java.text.DateFormat;
import java.util.ArrayList;
import java.util.Date;
import java.util.List;

/**
 * The saved reports, newest first: a tap opens the share sheet (AirDrop, Mail, Save to Files...). The same files are
 * in the Files app, under On My iPhone > HB Java > Reports.
 */
final class ReportsViewController extends UITableViewController {
    private static final String CELL = "report";

    private final AppStrings strings;
    private final List<File> reports = new ArrayList<>();

    ReportsViewController(AppStrings strings) {
        super(UITableViewStyle.InsetGrouped);
        this.strings = strings;
    }

    @Override
    public void viewDidLoad() {
        super.viewDidLoad();
        setTitle(strings.get("saved_reports"));
    }

    @Override
    public void viewWillAppear(boolean animated) {
        super.viewWillAppear(animated);
        reports.clear();
        reports.addAll(IosServices.reports().list());
        getTableView().reloadData();
    }

    @Override
    public long getNumberOfSections(UITableView tableView) {
        return 1;
    }

    @Override
    public long getNumberOfRowsInSection(UITableView tableView, long section) {
        return reports.size();
    }

    @Override
    public String getTitleForFooter(UITableView tableView, long section) {
        return reports.isEmpty() ? strings.get("no_saved_reports") : null;
    }

    @Override
    public UITableViewCell getCellForRow(UITableView tableView, NSIndexPath indexPath) {
        UITableViewCell cell = tableView.dequeueReusableCell(CELL);
        if (cell == null) {
            cell = new UITableViewCell(UITableViewCellStyle.Subtitle, CELL);
        }
        File report = reports.get(indexPath.getRow());
        UIListContentConfiguration configuration = UIListContentConfiguration.subtitleCellConfiguration();
        configuration.setText(report.getName());
        configuration.setSecondaryText(DateFormat.getDateTimeInstance(DateFormat.MEDIUM, DateFormat.SHORT, strings.locale())
                .format(new Date(report.lastModified())));
        cell.setContentConfiguration(configuration);
        cell.setAccessoryType(UITableViewCellAccessoryType.DisclosureIndicator);
        return cell;
    }

    @Override
    public void didSelectRow(UITableView tableView, NSIndexPath indexPath) {
        tableView.deselectRow(indexPath, true);
        int row = indexPath.getRow();
        if (row >= 0 && row < reports.size()) {
            Views.share(this, reports.get(row), tableView.getCellForRow(indexPath));
        }
    }
}
