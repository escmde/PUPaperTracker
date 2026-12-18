(function () {
    var root = document.querySelector('[data-paper-checker]');
    if (!root) return;

    var form = root.querySelector('[data-check-form]');
    var title = form.querySelector('#pc-title');
    var abstractInput = form.querySelector('#pc-abstract');
    var fileInput = form.querySelector('[data-file-input]');
    var dropzone = form.querySelector('[data-dropzone]');
    var fileCard = form.querySelector('[data-file-card]');
    var fileName = form.querySelector('[data-file-name]');
    var fileSize = form.querySelector('[data-file-size]');
    var fileStatus = form.querySelector('[data-file-status]');
    var checkButton = form.querySelector('[data-check-button]');
    var checkHint = form.querySelector('[data-check-hint]');
    var emptyResult = form.querySelector('[data-empty-result]');
    var processing = form.querySelector('[data-processing]');
    var resultContent = form.querySelector('[data-result-content]');
    var submitLink = form.querySelector('[data-submit-review]');
    var submitNote = form.querySelector('[data-submit-note]');
    var removeDialog = document.querySelector('[data-remove-dialog]');
    var busy = false;
    var hasResult = false;
    var transferPending = false;
    var returnToSubmit = new URLSearchParams(window.location.search).get('returnToSubmit') === '1';
    var returnMetadata = null;
    var verificationStored = false;
    var studentId = root.getAttribute('data-student-id');

    function setSubmitLinkLabel() {
        var text = returnToSubmit ? 'Return to Submit for Review ' : 'Submit for review ';
        if (submitLink.firstChild) submitLink.firstChild.textContent = text;
    }

    function setError(key, message) {
        var target = form.querySelector('[data-error-for="' + key + '"]');
        if (target) target.textContent = message || '';
    }

    function clearErrors() {
        ['title', 'abstract', 'file'].forEach(function (key) { setError(key, ''); });
    }

    function clearResult() {
        hasResult = false;
        emptyResult.hidden = false;
        processing.hidden = true;
        resultContent.hidden = true;
        submitNote.hidden = true;
        submitLink.classList.add('is-disabled');
        submitLink.setAttribute('aria-disabled', 'true');
        submitLink.setAttribute('tabindex', '-1');
        if (fileInput.files.length) fileStatus.textContent = 'Not yet checked';
        refreshAction();
    }

    function refreshAction() {
        var ready = title.value.trim().length > 0 && abstractInput.value.trim().length > 0 && fileInput.files.length > 0;
        checkButton.disabled = busy || !ready;
        if (busy) checkHint.textContent = 'Checking your paper against the archive...';
        else if (!title.value.trim()) checkHint.textContent = 'Enter a title to enable Check Paper.';
        else if (!abstractInput.value.trim()) checkHint.textContent = 'Enter a brief summary to enable Check Paper.';
        else if (!fileInput.files.length) checkHint.textContent = 'Upload a PDF or DOCX file before checking.';
        else checkHint.textContent = '';
    }

    function formatPercent(value) {
        var number = Number(value) || 0;
        return number.toFixed(2) + '%';
    }

    function formatBytes(bytes) {
        if (bytes < 1024 * 1024) return Math.max(1, Math.round(bytes / 1024)) + ' KB';
        return (bytes / (1024 * 1024)).toFixed(1) + ' MB';
    }

    function showFile(file) {
        if (!file) return;
        fileName.textContent = file.name;
        fileSize.textContent = (file.name.toLowerCase().endsWith('.docx') ? 'DOCX' : 'PDF') + ' | ' + formatBytes(file.size);
        fileStatus.textContent = 'Not yet checked';
        dropzone.hidden = true;
        fileCard.hidden = false;
        clearErrors();
        clearResult();
    }

    function clearFile() {
        fileInput.value = '';
        fileCard.hidden = true;
        dropzone.hidden = false;
        fileName.textContent = '';
        fileSize.textContent = '';
        fileStatus.textContent = 'Not yet checked';
        clearErrors();
        clearResult();
    }

    function renderResult(data) {
        var flagged = !!data.isFlagged;
        var tone = flagged ? 'is-flagged' : 'is-within-limit';
        var overall = Math.max(Number(data.titlePercent) || 0, Number(data.abstractPercent) || 0, Number(data.pdfPercent) || 0);

        resultContent.classList.toggle('is-flagged', flagged);
        resultContent.classList.toggle('is-within-limit', !flagged);
        form.querySelector('[data-analysis-banner]').className = 'pc-analysis-banner ' + tone;
        form.querySelector('[data-status-icon]').textContent = flagged ? '!' : '✓';
        form.querySelector('[data-analysis-title]').textContent = 'Analysis Complete!';
        form.querySelector('[data-analysis-copy]').textContent = flagged
            ? 'Your paper has a high similarity percentage.'
            : 'Your paper has a low similarity percentage.';
        form.querySelector('[data-overview]').className = 'pc-overview ' + tone;
        form.querySelector('[data-overall-status]').textContent = flagged ? 'Flagged' : 'Within the limit';
        form.querySelector('[data-overall-score]').textContent = formatPercent(overall);
        form.querySelector('[data-breakdown-toggle]').classList.toggle('is-flagged', flagged);

        var breakdown = form.querySelector('[data-breakdown-content]');
        breakdown.replaceChildren();
        [
            { name: 'Title', score: data.titlePercent, threshold: data.titleThreshold, flagged: data.titleFlagged },
            { name: 'Brief Summary', score: data.abstractPercent, threshold: data.abstractThreshold, flagged: data.abstractFlagged },
            { name: 'Full Manuscript', score: data.pdfPercent, threshold: data.pdfThreshold, flagged: data.pdfFlagged }
        ].forEach(function (metric) {
            var item = document.createElement('article');
            item.className = 'pc-breakdown-item' + (metric.flagged ? ' is-flagged' : '');
            var top = document.createElement('div');
            top.className = 'pc-breakdown-item-top';
            var label = document.createElement('strong');
            label.textContent = metric.name;
            var status = document.createElement('span');
            status.className = 'pc-metric-pill' + (metric.flagged ? ' is-flagged' : '');
            status.textContent = metric.flagged ? 'Flagged' : 'Within limit';
            top.append(label, status);
            var detail = document.createElement('div');
            detail.className = 'pc-breakdown-item-detail';
            var highest = document.createElement('span');
            highest.textContent = 'Highest similarity found: ' + formatPercent(metric.score);
            var maximum = document.createElement('span');
            maximum.textContent = 'Maximum allowed: ' + formatPercent(metric.threshold);
            detail.append(highest, maximum);
            item.append(top, detail);
            breakdown.append(item);
        });

        var matches = form.querySelector('[data-matches]');
        matches.replaceChildren();
        var items = Array.isArray(data.matches) ? data.matches : [];
        form.querySelector('[data-matches-empty]').hidden = items.length > 0;
        form.querySelector('[data-matches-wrap]').hidden = items.length === 0;
        items.forEach(function (match) {
            var row = document.createElement('tr');
            var titleCell = document.createElement('td');
            if (match.isRepository && match.archivePaperId) {
                var link = document.createElement('a');
                link.href = '/Student/Details/' + encodeURIComponent(match.archivePaperId);
                link.textContent = match.title;
                link.className = 'pc-match-link';
                link.title = 'Open the matched repository record';
                titleCell.append(link);
            } else {
                titleCell.textContent = match.title;
            }
            row.append(titleCell);
            [formatPercent(match.titlePercent), formatPercent(match.abstractPercent), formatPercent(match.pdfPercent)]
                .forEach(function (value) {
                    var cell = document.createElement('td');
                    cell.textContent = value;
                    row.append(cell);
                });
            matches.append(row);
        });

        hasResult = true;
        processing.hidden = true;
        emptyResult.hidden = true;
        resultContent.hidden = false;
        submitNote.hidden = false;
        fileStatus.textContent = 'Checked · ' + formatPercent(overall) + ' similarity · ' + (flagged ? 'Flagged' : 'Within limit');
        submitLink.classList.remove('is-disabled');
        submitLink.setAttribute('aria-disabled', 'false');
        submitLink.removeAttribute('tabindex');
        refreshAction();
    }

    dropzone.addEventListener('click', function () { fileInput.click(); });
    dropzone.addEventListener('keydown', function (event) {
        if (event.key === 'Enter' || event.key === ' ') {
            event.preventDefault();
            fileInput.click();
        }
    });
    dropzone.addEventListener('dragover', function (event) {
        event.preventDefault();
        dropzone.classList.add('is-dragging');
    });
    dropzone.addEventListener('dragleave', function () { dropzone.classList.remove('is-dragging'); });
    dropzone.addEventListener('drop', function (event) {
        event.preventDefault();
        dropzone.classList.remove('is-dragging');
        var file = event.dataTransfer.files && event.dataTransfer.files[0];
        if (!file) return;
        var transfer = new DataTransfer();
        transfer.items.add(file);
        fileInput.files = transfer.files;
        showFile(file);
        refreshAction();
    });
    fileInput.addEventListener('change', function () {
        verificationStored = false;
        if (fileInput.files.length) showFile(fileInput.files[0]);
        else clearFile();
        refreshAction();
    });
    form.querySelector('[data-replace-file]').addEventListener('click', function () { fileInput.click(); });
    form.querySelector('[data-remove-file]').addEventListener('click', function () { removeDialog.showModal(); });
    removeDialog.querySelector('[data-cancel-remove]').addEventListener('click', function () { removeDialog.close(); });
    removeDialog.querySelector('[data-confirm-remove]').addEventListener('click', function () {
        removeDialog.close();
        clearFile();
    });

    form.querySelector('[data-breakdown-toggle]').addEventListener('click', function (event) {
        var button = event.currentTarget;
        var panel = form.querySelector('[data-breakdown-content]');
        var expanded = button.getAttribute('aria-expanded') === 'true';
        button.setAttribute('aria-expanded', expanded ? 'false' : 'true');
        panel.hidden = expanded;
    });

    [title, abstractInput].forEach(function (input) {
        input.addEventListener('input', function () {
            clearErrors();
            if (hasResult) clearResult();
            refreshAction();
        });
    });

    form.addEventListener('submit', async function (event) {
        event.preventDefault();
        clearErrors();
        if (!title.value.trim()) setError('title', 'Enter a paper title.');
        if (!abstractInput.value.trim()) setError('abstract', 'Enter your brief summary.');
        if (!fileInput.files.length) setError('file', 'Upload a PDF or DOCX file before checking.');
        if (!title.value.trim() || !abstractInput.value.trim() || !fileInput.files.length || busy) return;

        busy = true;
        hasResult = false;
        emptyResult.hidden = true;
        resultContent.hidden = true;
        processing.hidden = false;
        submitNote.hidden = true;
        submitLink.classList.add('is-disabled');
        submitLink.setAttribute('aria-disabled', 'true');
        submitLink.setAttribute('tabindex', '-1');
        fileStatus.textContent = 'Checking...';
        refreshAction();

        try {
            var response = await fetch(root.getAttribute('data-check-url'), {
                method: 'POST',
                body: new FormData(form),
                credentials: 'same-origin'
            });
            var data = await response.json();
            if (!response.ok) throw new Error(data.message || 'The paper could not be checked. Try again.');
            renderResult(data);
            if (window.pupReviewFileTransfer) {
                try {
                    if (returnToSubmit && returnMetadata) {
                        returnMetadata = Object.assign({}, returnMetadata, {
                            title: title.value,
                            abstract: abstractInput.value
                        });
                    }
                    await window.pupReviewFileTransfer.markChecked(studentId, fileInput.files[0], {
                        title: title.value.trim(),
                        abstract: abstractInput.value
                    }, returnToSubmit ? returnMetadata : undefined);
                    verificationStored = true;
                } catch (storageError) {
                    verificationStored = false;
                    setError('file', 'The paper was checked, but its verification could not be saved for the return step. Keep this page open and try again.');
                }
            }
        } catch (error) {
            processing.hidden = true;
            emptyResult.hidden = false;
            fileStatus.textContent = 'Not yet checked';
            setError('file', error.message || 'The paper could not be checked. Try again.');
        } finally {
            busy = false;
            refreshAction();
        }
    });

    submitLink.addEventListener('click', async function (event) {
        if (!hasResult || submitLink.getAttribute('aria-disabled') === 'true') {
            event.preventDefault();
            return;
        }
        event.preventDefault();
        if (transferPending) return;

        transferPending = true;
        submitNote.textContent = 'Preparing your review form...';
        var file = fileInput.files[0];
        var transferFailed = false;

        try {
            if (!window.pupReviewFileTransfer || !file) throw new Error('File transfer is unavailable.');
            if (returnToSubmit) {
                if (!verificationStored || !returnMetadata || !returnMetadata.returnUrl) {
                    throw new Error('The checked document could not be linked to the review form.');
                }
                var backUrl = new URL(returnMetadata.returnUrl, window.location.href);
                backUrl.searchParams.set('paperChecked', '1');
                window.location.assign(backUrl.toString());
                return;
            }

            await window.pupReviewFileTransfer.save(studentId, file, {
                flow: 'checker-to-submit',
                title: title.value.trim(),
                abstract: abstractInput.value
            });
        } catch (error) {
            if (returnToSubmit) {
                submitNote.textContent = error.message || 'The checked document could not be returned. Please keep this page open and try again.';
                transferPending = false;
                return;
            }
            transferFailed = true;
        }

        var url = new URL(root.getAttribute('data-submit-url'), window.location.href);
        url.searchParams.set('title', title.value.trim());
        url.searchParams.set('abstractText', abstractInput.value.trim());
        if (transferFailed) url.searchParams.set('fileTransferUnavailable', '1');
        window.location.assign(url.toString());
    });

    refreshAction();
    setSubmitLinkLabel();

    if (returnToSubmit && window.pupReviewFileTransfer) {
        window.pupReviewFileTransfer.load(studentId).then(function (record) {
            if (!record || !record.file || !record.metadata || record.metadata.flow !== 'submit-to-checker') {
                setError('file', 'The replacement document could not be restored. Select it again to run Paper Checker.');
                return;
            }
            returnMetadata = record.metadata;
            title.value = returnMetadata.title || '';
            abstractInput.value = returnMetadata.abstract || '';
            var transfer = new DataTransfer();
            transfer.items.add(record.file);
            fileInput.files = transfer.files;
            showFile(record.file);
            refreshAction();
        }).catch(function () {
            setError('file', 'The replacement document could not be restored. Select it again to run Paper Checker.');
        });
    }
})();
