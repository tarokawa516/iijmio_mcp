namespace IijmioMcp.Desktop;

internal sealed partial class BalanceBrowser
{
    // Only category codes, fixed action names and validated numeric values leave WebView2.
    private const string InspectPage = $$"""
        ((expected) => {
            const live = location.origin === 'https://{{LiveHost}}';
            const demo = location.origin === 'https://{{DemoHost}}' && location.pathname === '/index.html';
            if (!live && !demo || !document.body) return null;
            const text = element => (element.innerText ?? '').normalize('NFKC').replace(/\s+/g, ' ').trim();
            const shown = element => element.checkVisibility({ visibilityProperty: true, opacityProperty: true });
            const visible = (selector, root = document) => Array.from(root.querySelectorAll(selector)).filter(shown);
            const headings = visible('h1,h2,h3,[role=heading]');
            const titles = headings.map(text);
            const alerts = visible('[role=alert],[aria-live]').map(text);
            const balanceUrl = 'https://{{LiveHost}}{{BalancePath}}';
            const balancePath = live && location.pathname === '{{BalancePath}}' && !location.search;
            const balanceHeading = titles.some(title => title.startsWith('データ残量照会'));
            const dialogs = visible('dialog[open],[role=dialog],[role=alertdialog],[aria-modal=true],.modal.show')
                .filter(element => !element.closest('header,nav,footer'));
            const noticeHeadings = headings.filter(heading => /mio優待券のお知らせ|キャンペーンのお知らせ/.test(text(heading)));
            const dismissLabel = /^(閉じる|とじる|後で|あとで|今はしない)$/;
            let informalDialog = null;
            if (!dialogs.length && noticeHeadings.length === 1) {
                for (let node = noticeHeadings[0].parentElement, depth = 0; node && depth < 4 &&
                     !node.matches('body,main,header,nav,footer'); node = node.parentElement, depth++) {
                    if (text(node).startsWith(text(noticeHeadings[0])) &&
                        visible('button', node).some(button => dismissLabel.test(text(button)))) {
                        informalDialog = node;
                        break;
                    }
                }
            }
            const dialog = dialogs.length === 1 ? dialogs[0] : informalDialog;
            const formControls = 'input:not([type=hidden]),textarea,select';
            const screenText = dialog ? text(dialog) : titles.join(' ');
            const balanceLink = visible('a[href]').some(link => link.href === balanceUrl);
            const risk = /同意(?:する|が必要)|承諾|利用規約|本人確認|申し込(?:む|みを続ける)|購入(?:する|手続き)|契約を変更|支払う|解約(?:する|手続き)/;
            if (visible('input[autocomplete=one-time-code],iframe[src*="captcha" i]').length ||
                [...titles, ...alerts, screenText].some(label => /二段階認証|追加認証|認証コードの入力|CAPTCHA/i.test(label)))
                return { state: 'additional_auth' };
            if ([...titles, ...alerts, screenText].some(label => /メンテナンス(中|のお知らせ|を実施)|サービス停止中/.test(label)))
                return { state: 'maintenance' };
            const loginPath = live && location.pathname === '{{LoginPath}}';
            const rejected = /(?:ID|パスワード).{0,30}(?:正しくありません|一致しません|が違います|誤りがあります)|ログインに失敗/i;
            if (alerts.some(label => rejected.test(label)) || (loginPath && rejected.test(text(document.body))))
                return { state: 'login_rejected' };
            if (visible('input[type=password]').length) return { state: 'login_required' };

            const topics = [
                ['mio_coupon', /mio優待券/], ['service', /サービス照会|サービス利用状況照会|ご利用サービスの確認/],
                ['campaign', /キャンペーン|ご愛顧感謝特典/], ['notice', /お知らせ|ご案内/],
                ['maintenance', /メンテナンス/], ['authentication', /本人確認|認証コード/], ['confirmation', risk]
            ].filter(([, pattern]) => pattern.test(screenText)).map(([topic]) => topic);
            const buttons = dialog ? visible('button', dialog).filter(button =>
                !button.disabled && !button.form && button.getAttribute('aria-disabled') !== 'true' &&
                button.getAttribute('type') !== 'submit' && !button.hasAttribute('popovertarget') &&
                dismissLabel.test(text(button))) : [];
            const knownNotice = topics.some(topic => ['mio_coupon', 'campaign', 'notice'].includes(topic));
            const risky = topics.includes('confirmation') || topics.includes('authentication') || topics.includes('maintenance');
            const wholePage = !dialogs.length && !informalDialog && !balanceHeading;
            const mayDismiss = dialog && knownNotice && !risky && !visible(formControls, dialog).length &&
                !visible('iframe', dialog).length && buttons.length === 1;
            const serviceHeading = titles.some(title => /^(サービス照会|サービス利用状況照会|ご利用サービスの確認)$/.test(title));
            const mayOpenBalance = wholePage && !risky && !visible(formControls).length &&
                (demo ? !!document.querySelector('[data-demo-balance]') :
                    (serviceHeading && !risk.test(text(document.querySelector('main') ?? document.body))) ||
                    (balanceLink && knownNotice));
            const action = mayDismiss ? 'dismiss' : mayOpenBalance ? 'open_balance' : null;
            const surface = dialogs.length || informalDialog ? 'dialog' : 'page';
            const stamp = [surface, action, ...topics].join('|');

            if (expected !== null) {
                if (!action || expected !== stamp) return false;
                if (action === 'dismiss') buttons[0].click();
                if (action === 'open_balance' && demo) document.querySelector('[data-demo-balance]').click();
                return true;
            }

            if (dialogs.length || informalDialog || noticeHeadings.length || (!balanceHeading && topics.length))
                return { state: 'intermediate', screen: { topics, surface, action, stamp } };
            if (loginPath) return { state: 'login_required' };
            if (live && !balancePath && location.pathname === '/member/' && balanceLink)
                return { state: 'member_home' };
            if (!balanceHeading || (!balancePath && !demo))
                return { state: 'unknown', screen: { topics, surface, action: null, stamp } };

            const sameLabel = element => element.textContent.normalize('NFKC').trim() === '総残量' && shown(element);
            const possibleLabels = Array.from(document.querySelectorAll('th,dt,td,dd,span,div,p,strong,b,label'))
                .filter(sameLabel);
            const labels = possibleLabels.filter(label =>
                !possibleLabels.some(other => label !== other && label.contains(other)));
            if (!labels.length) return { state: 'unknown' };

            const values = labels.map(label => {
                let amount = null;
                let scope = 'displayed';
                for (let node = label.parentElement, depth = 0; node && node !== document.body && depth < 11;
                     node = node.parentElement, depth++) {
                    if (labels.some(other => other !== label && node.contains(other))) break;
                    const row = text(node);
                    if (row.length > 1400) break;
                    amount ??= /総残量\s*(\d+(?:\.\d+)?)\s*GB\b/.exec(row)?.[1] ?? null;
                    if (/\bhdg\d+\b/i.test(row) && !/\bhdc\d+\b|データシェア中/i.test(row)) {
                        scope = 'share_group';
                        if (amount !== null) break;
                    } else if (/\bhdc\d+\b|データシェア中/i.test(row)) {
                        scope = 'line';
                        if (amount !== null) break;
                    }
                }
                return { amount, scope };
            });
            return { state: 'balance', values };
        })
        """;
}
