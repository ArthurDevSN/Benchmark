package io.github.hardwarebenchmark.java.ios;

import org.robovm.apple.foundation.NSAutoreleasePool;
import org.robovm.apple.uikit.UIApplication;
import org.robovm.apple.uikit.UIApplicationDelegateAdapter;
import org.robovm.apple.uikit.UIApplicationLaunchOptions;
import org.robovm.apple.uikit.UISceneConfiguration;
import org.robovm.apple.uikit.UISceneConnectionOptions;
import org.robovm.apple.uikit.UISceneSession;

/**
 * The application delegate: starts the services at launch and gives UIKit the scene that shows the app's window
 * (the UIScene life cycle, which Apple requires of apps built with the newest SDKs).
 */
public final class IosMain extends UIApplicationDelegateAdapter {
    @Override
    public boolean didFinishLaunching(UIApplication application, UIApplicationLaunchOptions launchOptions) {
        IosServices.initialize();
        return true;
    }

    /** Info.plist declares scenes without configurations: each new scene gets the app's one window here. */
    @Override
    public UISceneConfiguration getConfigurationForConnectingSceneSession(UIApplication application, UISceneSession session,
            UISceneConnectionOptions options) {
        UISceneConfiguration configuration = new UISceneConfiguration("Default Configuration", session.getRole());
        configuration.setDelegateClass(SceneDelegate.class);
        return configuration;
    }

    public static void main(String[] args) {
        try (NSAutoreleasePool pool = new NSAutoreleasePool()) {
            UIApplication.main(args, null, IosMain.class);
        }
    }
}
