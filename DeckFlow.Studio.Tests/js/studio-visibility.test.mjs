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
    const window = { setTimeout, clearTimeout, setInterval, clearInterval };
    runInNewContext(script, { document, window, ...window });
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

function createPage(canDeliver = () => true) {
    const calls = [];
    const delivered = [];
    return {
        calls,
        delivered,
        async invokeMethodAsync(method, hidden) {
            calls.push([method, hidden]);
            if (!canDeliver()) {
                throw new Error("Blazor disconnected");
            }
            delivered.push([method, hidden]);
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

// These tests assume a timer retries within a few seconds, without relying on its exact delay.
const retryWindowMs = 5_000;

test("rejected_report_is_delivered_when_calls_succeed_again", async ({ mock }) => {
    mock.timers.enable({ apis: ["setTimeout", "setInterval"] });
    const browser = createBrowser(true);
    let connected = true;
    const page = createPage(() => connected);
    browser.visibility.watch("run", page);

    connected = false;
    browser.changeVisibility(false);
    await Promise.resolve();
    assert.deepEqual(page.calls, [["OnTabVisibilityChanged", true], ["OnTabVisibilityChanged", false]]);
    assert.deepEqual(page.delivered, [["OnTabVisibilityChanged", true]]);

    connected = true;
    mock.timers.tick(retryWindowMs);
    await Promise.resolve();

    assert.deepEqual(page.delivered, [["OnTabVisibilityChanged", true], ["OnTabVisibilityChanged", false]]);
});

test("only_latest_state_is_delivered_after_failures", async ({ mock }) => {
    mock.timers.enable({ apis: ["setTimeout", "setInterval"] });
    const browser = createBrowser();
    let connected = false;
    const page = createPage(() => connected);
    browser.visibility.watch("run", page);
    browser.changeVisibility(true);
    await Promise.resolve();
    browser.changeVisibility(false);
    await Promise.resolve();
    assert.deepEqual(page.delivered, []);

    connected = true;
    mock.timers.tick(retryWindowMs);
    await Promise.resolve();

    mock.timers.tick(retryWindowMs);
    await Promise.resolve();

    assert.deepEqual(page.delivered, [["OnTabVisibilityChanged", false]]);
});

test("unwatch_stops_pending_redelivery", async ({ mock }) => {
    mock.timers.enable({ apis: ["setTimeout", "setInterval"] });
    const browser = createBrowser();
    let connected = false;
    const unwatched = createPage(() => connected);
    browser.visibility.watch("unwatched", unwatched);
    await Promise.resolve();
    browser.visibility.unwatch("unwatched");

    connected = true;
    mock.timers.tick(retryWindowMs);
    await Promise.resolve();
    assert.deepEqual(unwatched.calls, [["OnTabVisibilityChanged", false]]);

    connected = false;
    const replaced = createPage(() => connected);
    browser.visibility.watch("replaced", replaced);
    await Promise.resolve();

    connected = true;
    const current = createPage();
    browser.visibility.watch("current", current);
    await Promise.resolve();
    mock.timers.tick(retryWindowMs);
    await Promise.resolve();
    assert.deepEqual(replaced.calls, [["OnTabVisibilityChanged", false]]);
    assert.deepEqual(current.calls, [["OnTabVisibilityChanged", false]]);
});

test("delivered_report_is_not_repeated", async ({ mock }) => {
    mock.timers.enable({ apis: ["setTimeout", "setInterval"] });
    const browser = createBrowser();
    const page = createPage();
    browser.visibility.watch("run", page);
    browser.changeVisibility(true);
    await Promise.resolve();

    mock.timers.tick(retryWindowMs);
    await Promise.resolve();

    assert.deepEqual(page.calls, [["OnTabVisibilityChanged", false], ["OnTabVisibilityChanged", true]]);
});
