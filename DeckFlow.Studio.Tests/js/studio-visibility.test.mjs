import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
import { runInNewContext } from "node:vm";

const script = readFileSync(new URL("../../DeckFlow.Studio/wwwroot/js/studio-visibility.js", import.meta.url), "utf8");

function createBrowser(hidden = false, elements = new Map()) {
    const listeners = new Set();
    const document = {
        hidden,
        getElementById(id) {
            return elements.get(id) ?? null;
        },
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

function createPage(canDeliver = () => true, disconnectedReport = () => Promise.reject(new Error("Blazor disconnected"))) {
    const calls = [];
    const delivered = [];
    return {
        calls,
        delivered,
        invokeMethodAsync(method, hidden) {
            calls.push([method, hidden]);
            if (!canDeliver()) {
                return disconnectedReport();
            }
            delivered.push([method, hidden]);
            return Promise.resolve();
        }
    };
}

test("focusRow_focuses_only_the_matching_element_and_allows_scrolling", () => {
    const focusCalls = [];
    const browser = createBrowser(false, new Map([
        ["target", { focus: ({ preventScroll }) => focusCalls.push(["target", preventScroll]) }],
        ["other", { focus: ({ preventScroll }) => focusCalls.push(["other", preventScroll]) }]
    ]));

    browser.visibility.focusRow("target");

    assert.deepEqual(focusCalls, [["target", false]]);
});

test("focusRow_with_missing_element_does_not_focus_anything", () => {
    const focusCalls = [];
    const browser = createBrowser(false, new Map([
        ["other", { focus: () => focusCalls.push("other") }]
    ]));

    assert.doesNotThrow(() => browser.visibility.focusRow("missing"));
    assert.deepEqual(focusCalls, []);
});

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

// A disconnected invocation can stay pending forever. Retries should make progress
// within a few seconds without depending on an exact delay or retry mechanism.
const pendingReport = () => new Promise(() => {});
const hourMs = 60 * 60 * 1_000;

async function advanceTimers(timers, durationMs) {
    for (let elapsed = 0; elapsed < durationMs; elapsed += 1_000) {
        timers.tick(Math.min(1_000, durationMs - elapsed));
        await Promise.resolve();
    }
}

test("pending_report_is_delivered_when_calls_succeed_again", async ({ mock }) => {
    mock.timers.enable({ apis: ["setTimeout", "setInterval"] });
    const browser = createBrowser(true);
    let connected = true;
    const page = createPage(() => connected, pendingReport);
    browser.visibility.watch("run", page);
    await Promise.resolve();

    connected = false;
    browser.changeVisibility(false);
    assert.deepEqual(page.calls, [["OnTabVisibilityChanged", true], ["OnTabVisibilityChanged", false]]);
    assert.deepEqual(page.delivered, [["OnTabVisibilityChanged", true]]);

    connected = true;
    await advanceTimers(mock.timers, retryWindowMs);

    assert.deepEqual(page.delivered, [["OnTabVisibilityChanged", true], ["OnTabVisibilityChanged", false]]);
});

test("only_latest_state_is_delivered_after_pending_calls", async ({ mock }) => {
    mock.timers.enable({ apis: ["setTimeout", "setInterval"] });
    const browser = createBrowser(true);
    let connected = false;
    const page = createPage(() => connected, pendingReport);
    browser.visibility.watch("run", page);
    browser.changeVisibility(false);
    browser.changeVisibility(true);
    await advanceTimers(mock.timers, retryWindowMs);
    browser.changeVisibility(false);
    assert.deepEqual(page.delivered, []);

    connected = true;
    await advanceTimers(mock.timers, retryWindowMs);
    await advanceTimers(mock.timers, retryWindowMs);

    assert.deepEqual(page.delivered, [["OnTabVisibilityChanged", false]]);
});

test("unwatch_stops_redelivery_of_a_pending_report", async ({ mock }) => {
    mock.timers.enable({ apis: ["setTimeout", "setInterval"] });
    const browser = createBrowser();
    let connected = false;
    const page = createPage(() => connected, pendingReport);
    browser.visibility.watch("run", page);
    await Promise.resolve();
    browser.visibility.unwatch("run");

    connected = true;
    await advanceTimers(mock.timers, retryWindowMs);

    assert.deepEqual(page.calls, [["OnTabVisibilityChanged", false]]);
});

test("replacing_a_page_stops_redelivery_of_its_pending_report", async ({ mock }) => {
    mock.timers.enable({ apis: ["setTimeout", "setInterval"] });
    const browser = createBrowser(true);
    let connected = false;
    const replaced = createPage(() => connected, pendingReport);
    browser.visibility.watch("first", replaced);
    await Promise.resolve();

    connected = true;
    const current = createPage();
    browser.visibility.watch("second", current);
    await advanceTimers(mock.timers, retryWindowMs);

    assert.deepEqual(replaced.calls, [["OnTabVisibilityChanged", true]]);
    assert.deepEqual(current.calls, [["OnTabVisibilityChanged", true]]);
});

test("acknowledged_report_is_not_repeated", async ({ mock }) => {
    mock.timers.enable({ apis: ["setTimeout", "setInterval"] });
    const browser = createBrowser();
    const page = createPage();
    browser.visibility.watch("run", page);
    await Promise.resolve();
    await advanceTimers(mock.timers, hourMs);

    assert.deepEqual(page.calls, [["OnTabVisibilityChanged", false]]);
    assert.deepEqual(page.delivered, page.calls);
});

test("retry_waits_at_least_one_second_between_attempts", async ({ mock }) => {
    mock.timers.enable({ apis: ["setTimeout", "setInterval"] });
    for (const disconnectedReport of [undefined, pendingReport]) {
        const browser = createBrowser();
        const page = createPage(() => false, disconnectedReport);
        browser.visibility.watch("run", page);
        await Promise.resolve();
        await advanceTimers(mock.timers, 999);

        assert.deepEqual(page.calls, [["OnTabVisibilityChanged", false]]);
        browser.visibility.unwatch("run");
    }
});

test("retry_continues_while_reports_stay_undelivered", async ({ mock }) => {
    mock.timers.enable({ apis: ["setTimeout", "setInterval"] });
    const browser = createBrowser();
    const page = createPage(() => false, pendingReport);
    browser.visibility.watch("run", page);
    await Promise.resolve();
    await advanceTimers(mock.timers, 3 * retryWindowMs);

    assert.ok(page.calls.length >= 3, `Expected at least three attempts while disconnected, saw ${page.calls.length}`);

    await advanceTimers(mock.timers, hourMs - 3 * retryWindowMs);
    assert.ok(page.calls.length <= 3_601, `Expected at most 3601 attempts in one hour, saw ${page.calls.length}`);
});

test("late_result_of_a_replaced_page_does_not_touch_the_new_page", async ({ mock }) => {
    mock.timers.enable({ apis: ["setTimeout", "setInterval"] });
    const setTimeout = mock.method(globalThis, "setTimeout");
    const setInterval = mock.method(globalThis, "setInterval");
    const browser = createBrowser();
    const lateReport = Promise.withResolvers();
    const replaced = createPage(() => false, () => lateReport.promise);
    browser.visibility.watch("first", replaced);

    const current = createPage();
    browser.visibility.watch("second", current);
    await advanceTimers(mock.timers, retryWindowMs);
    const timeouts = setTimeout.mock.callCount();
    const intervals = setInterval.mock.callCount();

    lateReport.reject(new Error("Blazor disconnected"));
    await Promise.resolve();
    await advanceTimers(mock.timers, retryWindowMs);

    assert.equal(setTimeout.mock.callCount(), timeouts);
    assert.equal(setInterval.mock.callCount(), intervals);
    assert.deepEqual(replaced.calls, [["OnTabVisibilityChanged", false]]);
    assert.deepEqual(current.calls, [["OnTabVisibilityChanged", false]]);
});

test("stale_attempt_result_does_not_acknowledge", async ({ mock }) => {
    mock.timers.enable({ apis: ["setTimeout", "setInterval"] });
    const browser = createBrowser();
    const firstReport = Promise.withResolvers();
    const page = createPage(() => false, () => page.calls.length === 1 ? firstReport.promise : pendingReport());
    browser.visibility.watch("run", page);

    await Promise.resolve();
    await advanceTimers(mock.timers, 3_000);
    assert.equal(page.calls.length, 2);

    firstReport.resolve();
    await Promise.resolve();
    await advanceTimers(mock.timers, 3_000);

    assert.deepEqual(page.calls, Array(3).fill(["OnTabVisibilityChanged", false]));
});

test("tab_change_during_pending_report_is_still_reported", async ({ mock }) => {
    mock.timers.enable({ apis: ["setTimeout", "setInterval"] });
    const browser = createBrowser();
    const firstReport = Promise.withResolvers();
    const page = createPage(() => page.calls.length > 1, () => firstReport.promise);
    browser.visibility.watch("run", page);

    await Promise.resolve();
    browser.changeVisibility(true);
    assert.deepEqual(page.calls, [["OnTabVisibilityChanged", false]]);

    firstReport.resolve();
    await Promise.resolve();
    await advanceTimers(mock.timers, 3_000);

    assert.deepEqual(page.calls, [["OnTabVisibilityChanged", false], ["OnTabVisibilityChanged", true]]);
    assert.deepEqual(page.delivered, [["OnTabVisibilityChanged", true]]);
});

test("acknowledgement_clears_the_pending_timer", async ({ mock }) => {
    mock.timers.enable({ apis: ["setTimeout", "setInterval"] });
    const browser = createBrowser();
    const report = Promise.withResolvers();
    const page = createPage(() => false, () => report.promise);
    browser.visibility.watch("run", page);

    // Let the retry timer be scheduled before acknowledging the report.
    await Promise.resolve();
    report.resolve();
    await Promise.resolve();
    await advanceTimers(mock.timers, 3_000);

    assert.deepEqual(page.calls, [["OnTabVisibilityChanged", false]]);
});
