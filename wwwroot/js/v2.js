// PUPaperTracker V2: small helpers for the login / sign-up pages and the student navbar.
// Each piece looks for its own element, so this one file is safe to load on every V2 page.

(function () {
    // ---------- Show / hide password ----------
    document.querySelectorAll('[data-toggle-password]').forEach(function (button) {
        button.addEventListener('click', function () {
            var input = document.getElementById(button.getAttribute('data-toggle-password'));
            if (!input) return;
            var show = input.type === 'password';
            input.type = show ? 'text' : 'password';
            button.classList.toggle('is-shown', show);
            button.setAttribute('aria-label', show ? 'Hide password' : 'Show password');
        });
    });

    // ---------- The six boxes for the 6-digit code ----------
    var otpForm = document.querySelector('[data-otp-form]');
    if (otpForm) {
        var boxes = Array.prototype.slice.call(otpForm.querySelectorAll('.v2-otp-box'));
        var hidden = otpForm.querySelector('[data-otp-target]');

        var updateHidden = function () {
            hidden.value = boxes.map(function (b) { return b.value; }).join('');
        };

        boxes.forEach(function (box, index) {
            box.addEventListener('input', function () {
                box.value = box.value.replace(/\D/g, '').slice(-1);   // digits only, one per box
                updateHidden();
                if (box.value && index < boxes.length - 1) boxes[index + 1].focus();
            });

            box.addEventListener('keydown', function (e) {
                if (e.key === 'Backspace' && !box.value && index > 0) boxes[index - 1].focus();
                if (e.key === 'ArrowLeft' && index > 0) boxes[index - 1].focus();
                if (e.key === 'ArrowRight' && index < boxes.length - 1) boxes[index + 1].focus();
            });

            // Pasting the whole code into any box fills all six
            box.addEventListener('paste', function (e) {
                var text = (e.clipboardData || window.clipboardData).getData('text').replace(/\D/g, '').slice(0, boxes.length);
                if (!text) return;
                e.preventDefault();
                boxes.forEach(function (b, i) { b.value = text[i] || ''; });
                updateHidden();
                boxes[Math.min(text.length, boxes.length - 1)].focus();
            });
        });

        otpForm.addEventListener('submit', updateHidden);
        if (boxes.length) boxes[0].focus();
    }

    // ---------- Resend button: wait before it can be used again ----------
    document.querySelectorAll('[data-wait]').forEach(function (button) {
        var left = parseInt(button.getAttribute('data-wait'), 10) || 0;
        var label = button.textContent;
        if (left <= 0) return;

        button.disabled = true;
        var timer = setInterval(function () {
            left--;
            if (left <= 0) {
                clearInterval(timer);
                button.disabled = false;
                button.textContent = label;
            } else {
                button.textContent = label + ' (' + left + 's)';
            }
        }, 1000);
        button.textContent = label + ' (' + left + 's)';
    });

    // ---------- Go to another page after a few seconds (the "Account verified" screen) ----------
    var redirect = document.querySelector('[data-redirect-url]');
    if (redirect) {
        var delay = parseInt(redirect.getAttribute('data-redirect-delay'), 10) || 4000;
        setTimeout(function () { window.location.href = redirect.getAttribute('data-redirect-url'); }, delay);
    }

    // ---------- Student navbar: account menu ----------
    var menuButton = document.querySelector('[data-menu-toggle]');
    var menuPanel = document.querySelector('[data-menu-panel]');
    if (menuButton && menuPanel) {
        menuButton.addEventListener('click', function (e) {
            e.stopPropagation();
            var open = menuPanel.hidden;
            menuPanel.hidden = !open;
            menuButton.setAttribute('aria-expanded', open ? 'true' : 'false');
        });
        document.addEventListener('click', function (e) {
            if (!menuPanel.hidden && !menuPanel.contains(e.target)) {
                menuPanel.hidden = true;
                menuButton.setAttribute('aria-expanded', 'false');
            }
        });
    }

    if (menuButton && menuPanel) {
        document.addEventListener('keydown', function (e) {
            if (e.key === 'Escape' && !menuPanel.hidden) {
                menuPanel.hidden = true;
                menuButton.setAttribute('aria-expanded', 'false');
                menuButton.focus();
            }
        });
    }

    // ---------- Submit capacity: refresh when the exact member set changes ----------
    var capacityPanel = document.querySelector('[data-capacity-panel]');
    if (capacityPanel) {
        var capacityForm = document.querySelector('[data-capacity-form]');
        var memberIds = capacityForm && capacityForm.querySelector('[data-selected-member-ids]');
        var capacityUrl = capacityPanel.getAttribute('data-capacity-url');
        var isEdit = capacityPanel.getAttribute('data-is-edit') === 'true';
        var courseSelect = capacityForm && capacityForm.querySelector('[name="CourseCode"]');
        var capacitySequence = 0;

        var applyCapacity = function (data) {
            var count = Number(data.count) || 0;
            var limit = Number(data.limit) || 3;
            var remaining = data.remaining != null ? Number(data.remaining) : Math.max(0, limit - count);
            var atLimit = data.atLimit === true || count >= limit;
            var countLabel = capacityPanel.querySelector('[data-capacity-count]');
            if (countLabel) countLabel.textContent = count + ' / ' + limit;
            var bars = capacityPanel.querySelectorAll('[data-capacity-bar] span');
            Array.prototype.forEach.call(bars, function (bar, index) {
                if (index < limit) bar.classList.toggle('is-used', index < count);
            });
            var message = capacityPanel.querySelector('[data-capacity-message]');
            if (message) message.textContent = data.message || '';
            capacityPanel.classList.toggle('is-full', atLimit);
            // Keep the review / confirmation step on the same backend count as the form panel.
            var reviewCount = document.querySelector('[data-review-capacity-count]');
            if (reviewCount) {
                reviewCount.textContent = count + ' / ' + limit + ' proposals used \u00b7 ' + remaining
                    + ' slot' + (remaining === 1 ? '' : 's') + ' remaining';
            }
            var reviewMessage = document.querySelector('[data-review-capacity-message]');
            if (reviewMessage) reviewMessage.textContent = data.message || '';
            var reviewBars = document.querySelectorAll('[data-review-capacity-bar] span');
            Array.prototype.forEach.call(reviewBars, function (bar, index) {
                if (index < limit) bar.classList.toggle('is-used', index < count);
            });
            var canSubmitNew = data.canSubmitNew === true && !atLimit;
            var blocked = document.querySelector('[data-capacity-blocked]');
            if (blocked) blocked.hidden = isEdit || canSubmitNew;
            var finalSubmit = capacityForm && capacityForm.querySelector('[data-final-submit]');
            if (finalSubmit) finalSubmit.disabled = !isEdit && !canSubmitNew;
        };

        var refreshCapacity = function () {
            if (!capacityUrl || !memberIds || isEdit) return;
            var sequence = ++capacitySequence;
            var query = capacityUrl + (capacityUrl.indexOf('?') >= 0 ? '&' : '?')
                + 'coAuthorIds=' + encodeURIComponent(memberIds.value || '')
                + '&courseCode=' + encodeURIComponent(courseSelect ? courseSelect.value : '');
            fetch(query, { headers: { 'X-Requested-With': 'fetch' } })
                .then(function (response) {
                    if (!response.ok) throw new Error('capacity lookup failed');
                    return response.json();
                })
                .then(function (data) { if (sequence === capacitySequence) applyCapacity(data); })
                .catch(function () {
                    if (sequence !== capacitySequence) return;
                    var message = capacityPanel.querySelector('[data-capacity-message]');
                    if (message) message.textContent = 'Group capacity is unavailable right now. Try again before submitting.';
                    var reviewMessage = document.querySelector('[data-review-capacity-message]');
                    if (reviewMessage) reviewMessage.textContent = 'Group capacity is unavailable right now. Try again before submitting.';
                    var finalSubmit = capacityForm && capacityForm.querySelector('[data-final-submit]');
                    if (finalSubmit && !isEdit) finalSubmit.disabled = true;
                });
        };

        if (memberIds) memberIds.addEventListener('change', refreshCapacity);
        if (courseSelect) courseSelect.addEventListener('change', refreshCapacity);
    }

    // ---------- Repository loading skeleton ----------
    var repoForm = document.querySelector('[data-repo-form]');
    if (repoForm) {
        repoForm.addEventListener('submit', function () {
            var results = document.querySelector('[data-repo-results]');
            var loading = document.querySelector('[data-repo-loading]');
            if (!results || !loading) return;
            loading.hidden = false;
            results.querySelectorAll('.v2-repo-grid, .v2-state-panel').forEach(function (section) {
                section.hidden = true;
            });
        });
    }

    // Links for modules that come in later phases do nothing
    document.querySelectorAll('.is-soon').forEach(function (link) {
        link.addEventListener('click', function (e) { e.preventDefault(); });
    });

    // ---------- Admin / Faculty sidebar toggle (small screens) ----------
    var sidebarToggle = document.querySelector('[data-sidebar-toggle]');
    var sidebar = document.getElementById('v2-sidebar');
    if (sidebarToggle && sidebar) {
        sidebarToggle.addEventListener('click', function (e) {
            e.stopPropagation();
            var open = sidebar.classList.toggle('is-open');
            sidebarToggle.setAttribute('aria-expanded', open ? 'true' : 'false');
        });
        document.addEventListener('click', function (e) {
            if (sidebar.classList.contains('is-open') && !sidebar.contains(e.target)) {
                sidebar.classList.remove('is-open');
                sidebarToggle.setAttribute('aria-expanded', 'false');
            }
        });
        document.addEventListener('keydown', function (e) {
            if (e.key === 'Escape' && sidebar.classList.contains('is-open')) {
                sidebar.classList.remove('is-open');
                sidebarToggle.setAttribute('aria-expanded', 'false');
                sidebarToggle.focus();
            }
        });
    }
})();
