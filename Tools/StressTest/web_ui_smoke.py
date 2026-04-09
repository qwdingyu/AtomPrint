#!/usr/local/opt/python@3.10/bin/python3.10
import json
import os
import sys
import time
from pathlib import Path

from playwright.sync_api import sync_playwright, TimeoutError as PlaywrightTimeoutError


GOOD_LAYOUT = {
    "dpi": 203,
    "width": 50,
    "height": 30,
    "unit": "mm",
    "elements": [
        {"type": "text", "x": 3, "y": 3, "width": 20, "height": 5, "content": "ATOMPRINT OK", "fontSize": 12},
        {"type": "qrcode", "x": 28, "y": 2, "width": 16, "height": 16, "content": "https://atomprint.example/ok/123"},
    ],
}


def expect(condition: bool, message: str) -> None:
    if not condition:
        raise AssertionError(message)


def select_option_by_label_substring(page, selector: str, keyword: str) -> None:
    value = page.eval_on_selector(
        selector,
        """(sel, keyword) => {
            const options = Array.from(sel.options || []);
            const hit = options.find(opt => (opt.textContent || '').includes(keyword));
            return hit ? hit.value : '';
        }""",
        keyword,
    )
    expect(bool(value), f"Unable to find option containing '{keyword}' for {selector}")
    page.select_option(selector, value=value)


def main() -> int:
    base_url = os.environ["ATOMPRINT_UI_SMOKE_URL"]
    api_key = os.environ["ATOMPRINT_UI_SMOKE_API_KEY"]
    target_printer_name = os.environ["ATOMPRINT_UI_SMOKE_PRINTER_NAME"]
    screenshot_dir = Path(os.environ.get("ATOMPRINT_UI_SMOKE_ARTIFACT_DIR", "/tmp/atomprint_ui_smoke"))
    screenshot_dir.mkdir(parents=True, exist_ok=True)

    with sync_playwright() as p:
        browser = p.chromium.launch(headless=True)
        context = browser.new_context(viewport={"width": 1440, "height": 1200})
        context.add_init_script(
            """
            localStorage.setItem('bt_apikey', arguments[0]);
            localStorage.removeItem('bt_at_p');
            """,
            api_key,
        )
        page = context.new_page()

        try:
            page.goto(base_url, wait_until="networkidle", timeout=60000)

            page.screenshot(path=str(screenshot_dir / "01-home.png"))

            # Designer closure: validate -> print
            page.click('[data-tab="designer"]')
            page.wait_for_selector("#tpl-content")
            page.fill("#tpl-name", "UI Smoke Layout")
            page.fill("#tpl-content", json.dumps(GOOD_LAYOUT, ensure_ascii=False, indent=2))
            page.wait_for_function(
                "() => { const sel = document.querySelector('#designer-printer-select'); return !!sel && sel.options.length > 1; }",
                timeout=30000,
            )
            select_option_by_label_substring(page, "#designer-printer-select", target_printer_name)
            page.click('[data-action="validate-template"]')
            page.wait_for_function(
                "() => document.querySelector('#designer-preview') && document.querySelector('#designer-preview').textContent.includes('布局校验通过')",
                timeout=30000,
            )
            page.screenshot(path=str(screenshot_dir / "02-designer-validated.png"))

            page.click('[data-action="print-template"]')
            page.wait_for_function(
                "() => document.querySelector('#toast-container') && document.querySelector('#toast-container').textContent.includes('模板已发送到目标打印机')",
                timeout=30000,
            )

            # Maintenance closure: load integration status and diagnostics
            page.click('[data-tab="maintenance"]')
            page.wait_for_function(
                "() => document.querySelector('#maint-integration-meta') && !document.querySelector('#maint-integration-meta').textContent.includes('加载')",
                timeout=30000,
            )
            page.wait_for_function(
                "() => { const sel = document.querySelector('#maint-printer-select'); return !!sel && sel.options.length > 1; }",
                timeout=30000,
            )
            select_option_by_label_substring(page, "#maint-printer-select", target_printer_name)
            page.click('[data-action="fetch-deep-diagnostic"]')
            page.wait_for_function(
                "() => document.querySelector('#maint-fingerprint') && document.querySelector('#maint-fingerprint').textContent.includes('Printer_Model')",
                timeout=30000,
            )
            page.screenshot(path=str(screenshot_dir / "03-maintenance-diagnostic.png"))

            # Monitor closure: analysis summaries visible
            page.click('[data-tab="monitor"]')
            page.wait_for_function(
                "() => document.querySelector('#analysis-daily-summary') && !document.querySelector('#analysis-daily-summary').textContent.includes('加载中')",
                timeout=30000,
            )
            page.wait_for_function(
                "() => document.querySelector('#analysis-error-summary') && !document.querySelector('#analysis-error-summary').textContent.includes('加载中')",
                timeout=30000,
            )
            page.wait_for_function(
                "() => document.querySelector('#analysis-perf-summary') && !document.querySelector('#analysis-perf-summary').textContent.includes('加载中')",
                timeout=30000,
            )
            page.screenshot(path=str(screenshot_dir / "04-monitor-analysis.png"))

            # Assertions from final DOM snapshots
            expect(page.locator("#analysis-daily-summary .analysis-pill").count() > 0, "Analysis daily summary not rendered")

            print(json.dumps({
                "success": True,
                "artifacts": [str(p) for p in sorted(screenshot_dir.glob("*.png"))],
            }, ensure_ascii=False))
            browser.close()
            return 0
        except PlaywrightTimeoutError as ex:
            page.screenshot(path=str(screenshot_dir / "timeout.png"))
            print(json.dumps({
                "success": False,
                "error": f"timeout: {ex}",
                "artifacts": [str(p) for p in sorted(screenshot_dir.glob("*.png"))],
            }, ensure_ascii=False))
            browser.close()
            return 1
        except Exception as ex:
            page.screenshot(path=str(screenshot_dir / "error.png"))
            print(json.dumps({
                "success": False,
                "error": str(ex),
                "artifacts": [str(p) for p in sorted(screenshot_dir.glob("*.png"))],
            }, ensure_ascii=False))
            browser.close()
            return 1


if __name__ == "__main__":
    sys.exit(main())
