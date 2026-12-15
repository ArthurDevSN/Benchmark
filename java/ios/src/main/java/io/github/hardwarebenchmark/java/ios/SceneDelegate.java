package io.github.hardwarebenchmark.java.ios;

import io.github.hardwarebenchmark.java.ios.ui.MainViewController;

import org.robovm.apple.uikit.UINavigationController;
import org.robovm.apple.uikit.UIScene;
import org.robovm.apple.uikit.UISceneConnectionOptions;
import org.robovm.apple.uikit.UISceneSession;
import org.robovm.apple.uikit.UIWindow;
import org.robovm.apple.uikit.UIWindowScene;
import org.robovm.apple.uikit.UIWindowSceneDelegateAdapter;

/** The app's window: a navigation stack that starts on the benchmark screen. */
public final class SceneDelegate extends UIWindowSceneDelegateAdapter {
    private UIWindow window;

    @Override
    public void willConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions) {
        if (!(scene instanceof UIWindowScene)) {
            return;
        }
        IosServices.initialize();
        UIWindow created = new UIWindow((UIWindowScene) scene);
        created.setRootViewController(new UINavigationController(new MainViewController()));
        window = created;
        created.makeKeyAndVisible();
    }

    @Override
    public UIWindow getWindow() {
        return window;
    }

    @Override
    public void setWindow(UIWindow value) {
        window = value;
    }
}
