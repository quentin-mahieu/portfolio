// SafeVault registration form: submits JSON to the API and writes the response
// with textContent (never innerHTML), so a server message can never be parsed as HTML.
(function () {
  "use strict";

  var form = document.getElementById("register-form");
  var status = document.getElementById("form-status");

  if (!form || !status) {
    return;
  }

  form.addEventListener("submit", function (event) {
    event.preventDefault();

    var payload = {
      username: document.getElementById("username").value,
      email: document.getElementById("email").value,
      password: document.getElementById("password").value
    };

    fetch("/api/auth/register", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload)
    })
      .then(function (response) {
        return response.json().then(function (body) {
          return { ok: response.ok, body: body };
        });
      })
      .then(function (result) {
        if (result.ok) {
          status.textContent = "Account created for " + result.body.username + ".";
          form.reset();
        } else {
          status.textContent = result.body.error || "Registration failed.";
        }
      })
      .catch(function () {
        status.textContent = "The server could not be reached.";
      });
  });
})();
