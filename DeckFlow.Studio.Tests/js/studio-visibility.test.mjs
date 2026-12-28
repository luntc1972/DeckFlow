import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
import { runInNewContext } from "node:vm";

const script = readFileSync(new URL("../../DeckFlow.Studio/wwwroot/js/studio-visibility.js", import.meta.url), "utf8");

function createBrowser(hidden = false) {
    const listeners = new Set();
    const document = {
        hidden,
        addEventListener(type, listener) {
            assert.equal(type, "visibilitychange");
            listeners.add(listener);
        },
        removeEventListener(type, listener) {
            assert.equal(type, "visibilitychange");
            listeners.delete(listener);
        }
    };
    const window = {};
    runInNewContext(script, { document, window });
    return {
        visibility: window.studioVisibility,
        listeners,
        changeVisibility(value) {
            document.hidden = value;
            for (const listener of listeners) {
                listener();
            }
        }
    };
}

function createPage() {
    const calls = [];
    return {
        calls,
        async invokeMethodAsync(method, hidden) {
            calls.push([method, hidden]);
        }
    };
}

test("watch_reports_present_value_once", () => {
    for (const hidden of [true, false]) {
        const { visibility } = createBrowser(hidden);
        const page = createPage();

        visibility.watch("page", page);

        assert.deepEqual(page.calls, [["OnTabVisibilityChanged", hidden]]);
    }
});

test("visibilitychange_calls_page_method_with_boolean", () => {
    const browser = createBrowser();
    const page = createPage();
    browser.visibility.watch("page", page);

    browser.changeVisibility(true);
    browser.changeVisibility(false);

    assert.deepEqual(page.calls.slice(1), [
        ["OnTabVisibilityChanged", true],
        ["OnTabVisibilityChanged", false]
    ]);
});

test("watch_twice_keeps_one_listener", () => {
    const browser = createBrowser();
    const first = createPage();
    const second = createPage();

    browser.visibility.watch("first", first);
    browser.visibility.watch("second", second);
    browser.changeVisibility(true);

    assert.equal(browser.listeners.size, 1);
    assert.deepEqual(first.calls, [["OnTabVisibilityChanged", false]]);
    assert.deepEqual(second.calls, [["OnTabVisibilityChanged", false], ["OnTabVisibilityChanged", true]]);
});

test("unwatch_removes_listener", () => {
    const browser = createBrowser();
    const page = createPage();
    browser.visibility.watch("page", page);

    browser.visibility.unwatch("page");
    browser.changeVisibility(true);

    assert.equal(browser.listeners.size, 0);
    assert.deepEqual(page.calls, [["OnTabVisibilityChanged", false]]);
});

test("unwatch_of_replaced_page_keeps_the_new_listener", () => {
    const browser = createBrowser();
    const first = createPage();
    const second = createPage();
    browser.visibility.watch("first", first);
    browser.visibility.watch("second", second);

    browser.visibility.unwatch("first");
    browser.changeVisibility(true);

    assert.equal(browser.listeners.size, 1);
    assert.deepEqual(first.calls, [["OnTabVisibilityChanged", false]]);
    assert.deepEqual(second.calls, [["OnTabVisibilityChanged", false], ["OnTabVisibilityChanged", true]]);
});
