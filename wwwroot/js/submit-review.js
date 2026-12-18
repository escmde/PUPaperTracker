(function () {
    var page = document.querySelector('[data-submit-review-page]');
    var form = page && page.querySelector('.sr-card');
    if (!form) return;

    var entry = form.querySelector('[data-entry-view]');
    var review = form.querySelector('[data-review-view]');
    var reviewButton = form.querySelector('[data-review-details]');
    var editButton = form.querySelector('[data-edit-details]');
    var title = form.querySelector('[name="Title"]');
    var abstractInput = form.querySelector('[name="Abstract"]');
    var memberIds = form.querySelector('[data-selected-member-ids]');
    var memberSearch = form.querySelector('[data-member-search]');
    var memberAdd = form.querySelector('[data-member-add]');
    var suggestions = form.querySelector('[data-member-suggestions]');
    var selectedMembers = form.querySelector('[data-selected-members]');
    var memberFeedback = form.querySelector('[data-member-feedback]');
    var faculty = form.querySelector('[name="FacultyId"]');
    var fileInput = form.querySelector('[data-proposal-file]');
    var prompt = form.querySelector('[data-upload-prompt]');
    var fileCard = form.querySelector('[data-selected-file]');
    var carriedMessage = form.querySelector('[data-carried-message]');
    var fileWarning = form.querySelector('[data-file-check-warning]');
    var fileWarningCopy = fileWarning.querySelector('span');
    var checkedMessage = form.querySelector('[data-file-checked-message]');
    var checkReplacement = form.querySelector('[data-check-replacement]');
    var studentId = page.getAttribute('data-student-id');
    var searchUrl = page.getAttribute('data-search-url');
    var checkUrl = page.getAttribute('data-check-url');
    var selected = Object.create(null);
    var selectedCandidate = null;
    var searchTimer = null;
    var transferPending = false;
    var fileChangeSequence = 0;
    var editing = form.getAttribute('data-editing') === 'true';

    function parseIds(value) {
        return (value || '').split(/[,;\s]+/).map(function (id) { return id.trim().toUpperCase(); }).filter(Boolean);
    }

    function setFeedback(message, isError) {
        memberFeedback.textContent = message || '';
        memberFeedback.classList.toggle('is-error', !!isError);
    }

    function updateMemberIds() {
        memberIds.value = Object.keys(selected).join(', ');
        memberIds.dispatchEvent(new Event('input', { bubbles: true }));
        memberIds.dispatchEvent(new Event('change', { bubbles: true }));
    }

    function renderMembers() {
        selectedMembers.replaceChildren();
        Object.keys(selected).forEach(function (id) {
            var member = selected[id];
            var chip = document.createElement('div');
            chip.className = 'sr-member-chip';
            chip.dataset.memberId = member.idNumber;
            var detail = document.createElement('span');
            var name = document.createElement('strong');
            name.textContent = member.fullName;
            var number = document.createElement('small');
            number.textContent = member.idNumber;
            detail.append(name, number);
            var remove = document.createElement('button');
            remove.type = 'button';
            remove.dataset.removeMember = '';
            remove.setAttribute('aria-label', 'Remove ' + member.fullName);
            remove.textContent = '×';
            chip.append(detail, remove);
            selectedMembers.append(chip);
        });
        memberAdd.disabled = !selectedCandidate || Object.keys(selected).length >= 4;
    }

    function normalizeMember(member) {
        var idNumber = String(member.idNumber || '').trim().toUpperCase();
        return { idNumber: idNumber, fullName: String(member.fullName || idNumber) };
    }

    function renderSuggestions(list) {
        suggestions.replaceChildren();
        var available = list.map(normalizeMember).filter(function (member) {
            return member.idNumber && !selected[member.idNumber];
        });
        if (!available.length) {
            suggestions.hidden = true;
            return;
        }

        available.forEach(function (member) {
            var option = document.createElement('button');
            option.type = 'button';
            option.className = 'sr-member-suggestion';
            option.setAttribute('role', 'option');
            var name = document.createElement('strong');
            name.textContent = member.fullName;
            var id = document.createElement('small');
            id.textContent = member.idNumber;
            option.append(name, id);
            option.addEventListener('click', function () {
                selectedCandidate = member;
                memberAdd.disabled = Object.keys(selected).length >= 4;
                suggestions.hidden = true;
                memberSearch.value = member.fullName;
                setFeedback('Ready to add ' + member.fullName + '.', false);
                memberAdd.focus();
            });
            suggestions.append(option);
        });
        suggestions.hidden = false;
    }

    function fetchSuggestions(term) {
        fetch(searchUrl + '?term=' + encodeURIComponent(term), { credentials: 'same-origin' })
            .then(function (response) { return response.ok ? response.json() : []; })
            .then(renderSuggestions)
            .catch(function () { suggestions.hidden = true; });
    }

    function addSelectedMember() {
        if (!selectedCandidate) return;
        var member = normalizeMember(selectedCandidate);
        if (selected[member.idNumber]) {
            setFeedback(member.fullName + ' is already in the group.', true);
        } else if (Object.keys(selected).length >= 4) {
            setFeedback('You can add up to four group members.', true);
        } else {
            selected[member.idNumber] = member;
            renderMembers();
            updateMemberIds();
            setFeedback(member.fullName + ' was added to the group.', false);
        }
        selectedCandidate = null;
        memberSearch.value = '';
        memberAdd.disabled = true;
        suggestions.hidden = true;
        memberSearch.focus();
    }

    function findByIds(ids) {
        return Promise.all(ids.map(function (id) {
            return fetch(searchUrl + '?term=' + encodeURIComponent(id), { credentials: 'same-origin' })
                .then(function (response) { return response.ok ? response.json() : []; })
                .then(function (rows) {
                    var match = rows.map(normalizeMember).find(function (row) { return row.idNumber === id; });
                    return match || { idNumber: id, fullName: 'Student account not found' };
                })
                .catch(function () { return { idNumber: id, fullName: 'Student account could not be loaded' }; });
        }));
    }

    function setMembers(members, keepUnknownIds) {
        var ids = [];
        selected = Object.create(null);
        (members || []).forEach(function (value) {
            var member = normalizeMember(value);
            if (member.idNumber && !selected[member.idNumber] && Object.keys(selected).length < 4) {
                selected[member.idNumber] = member;
                ids.push(member.idNumber);
            }
        });
        if (keepUnknownIds) {
            parseIds(memberIds.value).forEach(function (id) {
                if (!selected[id] && Object.keys(selected).length < 4) {
                    selected[id] = { idNumber: id, fullName: 'Student account not found' };
                }
            });
        }
        renderMembers();
        updateMemberIds();
    }

    function selectedAdviser() {
        var adviserInput = form.querySelector('[data-course-adviser]');
        if (adviserInput) return adviserInput.value;
        var lockedAdviser = form.querySelector('.sr-adviser-field input:not([type="hidden"])');
        return lockedAdviser ? lockedAdviser.value : '';
    }

    function selectedCourse() {
        var select = form.querySelector('select[name="CourseCode"]');
        if (select) return select.value;
        var locked = form.querySelector('.sr-course-field input:not([type="hidden"])');
        return locked ? locked.value : '';
    }

    var courseSelect = form.querySelector('[data-course-select]');
    var adviserInput = form.querySelector('[data-course-adviser]');
    if (courseSelect && adviserInput) {
        courseSelect.addEventListener('change', function () {
            var option = courseSelect.options[courseSelect.selectedIndex];
            adviserInput.value = option && option.getAttribute('data-faculty') ? option.getAttribute('data-faculty') : 'Assigned course adviser';
        });
    }

    function memberSummary() {
        var names = Object.keys(selected).map(function (id) {
            return selected[id].fullName + ' (' + selected[id].idNumber + ')';
        });
        return names.length ? names.join('\n') : 'No additional members';
    }

    function formatBytes(bytes) {
        return bytes < 1024 * 1024
            ? Math.max(1, Math.round(bytes / 1024)) + ' KB'
            : (bytes / (1024 * 1024)).toFixed(1) + ' MB';
    }

    function updateFile(file) {
        if (!file) {
            fileCard.hidden = true;
            prompt.hidden = false;
            form.querySelector('[data-selected-name]').textContent = '';
            form.querySelector('[data-selected-size]').textContent = '';
            form.querySelector('[data-summary-file]').textContent = '';
            form.querySelector('[data-summary-file-size]').textContent = '';
            return;
        }
        form.querySelector('[data-selected-name]').textContent = file.name;
        form.querySelector('[data-selected-size]').textContent =
            (file.name.toLowerCase().endsWith('.docx') ? 'DOCX' : 'PDF') + ' | ' + formatBytes(file.size);
        form.querySelector('[data-summary-file]').textContent = file.name;
        form.querySelector('[data-summary-file-size]').textContent = formatBytes(file.size);
        prompt.hidden = true;
        fileCard.hidden = false;
    }

    function showUnverified(reason) {
        fileWarningCopy.textContent = reason || 'Run Paper Checker on this replacement before submitting it for review.';
        fileWarning.hidden = false;
        checkedMessage.hidden = true;
    }

    function verifyCurrentFile(file, sequence) {
        if (!file || !window.pupReviewFileTransfer) {
            showUnverified('Run Paper Checker on this replacement before submitting it for review.');
            return Promise.resolve(false);
        }
        return window.pupReviewFileTransfer.inspect(studentId, file, {
            title: title.value.trim(),
            abstract: abstractInput.value
        }).then(function (state) {
            if (sequence !== fileChangeSequence || fileInput.files[0] !== file) return false;
            if (state.checked) {
                fileWarning.hidden = true;
                checkedMessage.hidden = false;
                carriedMessage.hidden = true;
            } else {
                var message = !state.previouslyChecked
                    ? 'This document has not yet been checked in Paper Checker.'
                    : !state.sameFile
                        ? 'This replacement is different from the document last checked. Run Paper Checker before submitting it.'
                        : 'The title or abstract changed after this document was checked. Run Paper Checker again before submitting it.';
                showUnverified(message);
            }
            return state.checked;
        }).catch(function () {
            if (sequence === fileChangeSequence) showUnverified('Run Paper Checker on this replacement before submitting it for review.');
            return false;
        });
    }

    function restoreFormMetadata(metadata) {
        if (!metadata || metadata.flow !== 'submit-to-checker') return Promise.resolve();
        title.value = metadata.title || '';
        abstractInput.value = metadata.abstract || '';
        if (faculty && metadata.facultyId != null) faculty.value = String(metadata.facultyId);
        if (Array.isArray(metadata.members)) {
            setMembers(metadata.members, false);
        } else {
            memberIds.value = metadata.coAuthorIds || '';
            return findByIds(parseIds(memberIds.value)).then(function (members) { setMembers(members, false); });
        }
        return Promise.resolve();
    }

    function mayRestoreRecord(record) {
        if (!record || !record.file || !record.metadata) return false;
        if (record.metadata.flow === 'submit-to-checker') {
            try {
                return new URL(record.metadata.returnUrl, window.location.href).pathname === window.location.pathname;
            } catch (error) { return false; }
        }
        return !editing && record.metadata.flow === 'checker-to-submit'
            && title.value.trim() === String(record.metadata.title || '').trim()
            && abstractInput.value === String(record.metadata.abstract || '');
    }

    function restoreTransfer() {
        if (!window.pupReviewFileTransfer) return;
        window.pupReviewFileTransfer.load(studentId).then(function (record) {
            if (!mayRestoreRecord(record)) return;
            return restoreFormMetadata(record.metadata).then(function () {
                var transfer = new DataTransfer();
                transfer.items.add(record.file);
                fileInput.files = transfer.files;
                updateFile(record.file);
                carriedMessage.hidden = false;
                var sequence = ++fileChangeSequence;
                return verifyCurrentFile(record.file, sequence);
            });
        }).catch(function () { });
    }

    memberSearch.addEventListener('input', function () {
        clearTimeout(searchTimer);
        selectedCandidate = null;
        memberAdd.disabled = true;
        setFeedback('', false);
        var term = memberSearch.value.trim();
        if (term.length < 2 || Object.keys(selected).length >= 4) {
            suggestions.hidden = true;
            if (Object.keys(selected).length >= 4) setFeedback('You can add up to four group members.', true);
            return;
        }
        searchTimer = setTimeout(function () { fetchSuggestions(term); }, 220);
    });

    memberAdd.addEventListener('click', addSelectedMember);
    memberSearch.addEventListener('keydown', function (event) {
        if (event.key === 'Enter' && selectedCandidate) {
            event.preventDefault();
            addSelectedMember();
        }
    });

    selectedMembers.addEventListener('click', function (event) {
        var remove = event.target.closest('[data-remove-member]');
        if (!remove) return;
        var chip = remove.closest('[data-member-id]');
        if (!chip) return;
        delete selected[chip.dataset.memberId];
        renderMembers();
        updateMemberIds();
        setFeedback('Member removed from the group.', false);
    });

    document.addEventListener('click', function (event) {
        if (!event.target.closest('[data-member-picker]')) suggestions.hidden = true;
    });

    fileInput.addEventListener('change', function () {
        var file = fileInput.files[0] || null;
        var sequence = ++fileChangeSequence;
        carriedMessage.hidden = true;
        updateFile(file);
        if (!file) {
            fileWarning.hidden = true;
            checkedMessage.hidden = true;
            if (window.pupReviewFileTransfer) window.pupReviewFileTransfer.remove(studentId).catch(function () { });
            return;
        }
        verifyCurrentFile(file, sequence).then(function (isChecked) {
            if (!isChecked && window.pupReviewFileTransfer) window.pupReviewFileTransfer.remove(studentId).catch(function () { });
        });
    });

    [title, abstractInput].forEach(function (input) {
        input.addEventListener('input', function () {
            var file = fileInput.files[0];
            if (!file) return;
            var sequence = ++fileChangeSequence;
            verifyCurrentFile(file, sequence);
        });
    });

    form.querySelector('[data-replace-file]').addEventListener('click', function () { fileInput.click(); });
    form.querySelector('[data-clear-file]').addEventListener('click', function () {
        fileInput.value = '';
        fileInput.dispatchEvent(new Event('change', { bubbles: true }));
    });

    checkReplacement.addEventListener('click', async function () {
        var file = fileInput.files[0];
        if (!file || transferPending) return;
        transferPending = true;
        checkReplacement.disabled = true;
        checkReplacement.textContent = 'Preparing Paper Checker...';

        var members = Object.keys(selected).map(function (id) { return selected[id]; });
        var metadata = {
            flow: 'submit-to-checker',
            title: title.value,
            abstract: abstractInput.value,
            coAuthorIds: memberIds.value,
            members: members,
            facultyId: faculty ? faculty.value : '',
            returnUrl: window.location.href
        };

        try {
            await window.pupReviewFileTransfer.save(studentId, file, metadata);
            var url = new URL(checkUrl, window.location.href);
            url.searchParams.set('returnToSubmit', '1');
            window.location.assign(url.toString());
        } catch (error) {
            setFeedback('The document could not be prepared for Paper Checker. Try again, or choose the file again.', true);
            transferPending = false;
            checkReplacement.disabled = false;
            checkReplacement.textContent = 'Check this document';
        }
    });

    reviewButton.addEventListener('click', function () {
        if (!form.reportValidity()) return;
        form.querySelector('[data-summary-title]').textContent = title.value.trim();
        form.querySelector('[data-summary-abstract]').textContent = abstractInput.value.trim() || 'No abstract provided.';
        var courseSummary = form.querySelector('[data-summary-course]');
        if (courseSummary) courseSummary.textContent = selectedCourse() || 'Not selected';
        form.querySelector('[data-summary-members]').textContent = memberSummary();
        form.querySelector('[data-summary-adviser]').textContent = selectedAdviser();
        entry.hidden = true;
        review.hidden = false;
        form.querySelector('[data-final-submit]').focus();
        window.scrollTo({ top: 0, behavior: 'smooth' });
    });

    editButton.addEventListener('click', function () {
        review.hidden = true;
        entry.hidden = false;
        reviewButton.focus();
    });

    var initialIds = parseIds(memberIds.value);
    var existingChips = Array.from(selectedMembers.querySelectorAll('[data-member-id]'));
    existingChips.forEach(function (chip) {
        var id = chip.dataset.memberId.toUpperCase();
        var name = chip.querySelector('strong');
        selected[id] = { idNumber: id, fullName: name ? name.textContent : id };
    });
    var unresolvedIds = initialIds.filter(function (id) { return !selected[id]; });
    if (unresolvedIds.length) {
        findByIds(unresolvedIds).then(function (members) {
            members.forEach(function (member) {
                if (Object.keys(selected).length < 4) selected[member.idNumber] = member;
            });
            renderMembers();
        });
    }
    renderMembers();
    restoreTransfer();
})();
