/* =========================================================
   Portfolio Camille Laurent - JavaScript interactions
   1. Project details data (dialog)
   2. Light / dark theme
   3. Mobile navigation menu
   4. Project filters
   5. Project detail dialog
   6. Contact form validation
   7. Reveal animations, active nav link and back to top
   ========================================================= */

"use strict";

document.addEventListener("DOMContentLoaded", function () {
  initTheme();
  initMobileMenu();
  initFilters();
  initProjectDialog();
  initContactForm();
  initReveal();
  initScrollSpy();
  initBackToTop();
  initFooterYear();
});

/* 1. Project details data (dialog) */
var PROJECTS = {
  aurora: {
    title: "Aurora",
    category: "HTML et CSS",
    image: "images/projet-aurora.svg",
    alt: "Apercu du projet Aurora : galerie de photos aux teintes violettes et roses",
    description: "Aurora est une galerie de photos entierement construite en HTML et CSS. La grille s'adapte a la taille de l'ecran, du grand moniteur au smartphone, sans aucune ligne de JavaScript.",
    tags: ["HTML5", "CSS Grid", "Flexbox", "Transitions"],
    points: [
      "Grille responsive avec repeat(auto-fit, minmax())",
      "Effets de survol doux et transitions sur les images",
      "Structure semantique avec figure et figcaption"
    ]
  },
  meteo: {
    title: "Meteo Instant",
    category: "JavaScript",
    image: "images/projet-meteo.svg",
    alt: "Apercu du projet Meteo Instant : soleil, nuage et temperature de 18 degres",
    description: "Meteo Instant affiche la meteo d'une ville saisie par l'utilisateur. Les donnees sont recuperees de facon asynchrone avec fetch et affichees apres un etat de chargement clair.",
    tags: ["JavaScript", "fetch", "Async / await", "DOM"],
    points: [
      "Fonctions asynchrones et gestion des erreurs avec try / catch",
      "Etat de chargement et messages d'erreur accessibles",
      "Mise a jour dynamique du DOM sans recharger la page"
    ]
  },
  carnet: {
    title: "Carnet de lecture",
    category: "JavaScript",
    image: "images/projet-carnet.svg",
    alt: "Apercu du projet Carnet de lecture : un livre avec marque-page et une liste de suivi",
    description: "Carnet de lecture permet de noter les livres lus, en cours ou a lire. Les donnees sont enregistrees dans le navigateur avec localStorage : elles restent disponibles apres la fermeture de l'onglet.",
    tags: ["JavaScript", "localStorage", "JSON", "Formulaires"],
    points: [
      "Sauvegarde locale avec JSON.stringify et JSON.parse",
      "Ajout, changement de statut et suppression d'un livre",
      "Interface mise a jour instantanement apres chaque action"
    ]
  },
  accessible: {
    title: "Portfolio accessible",
    category: "Accessibilite",
    image: "images/projet-accessible.svg",
    alt: "Apercu du projet Portfolio accessible : fenetre de navigateur sombre avec fort contraste",
    description: "Ce projet explore les bonnes pratiques d'accessibilite numerique : navigation complete au clavier, contrastes eleves, textes alternatifs detailles et attributs ARIA pertinents.",
    tags: ["HTML5", "ARIA", "Contrastes", "Clavier"],
    points: [
      "Lien d'evitement vers le contenu principal",
      "Focus visible sur tous les elements interactifs",
      "Respect de la preference prefers-reduced-motion"
    ]
  },
  boutique: {
    title: "Boutique Verte",
    category: "HTML et CSS",
    image: "images/projet-boutique.svg",
    alt: "Apercu du projet Boutique Verte : plante en pot et cartes de produits",
    description: "Boutique Verte est une vitrine de produits de jardinage. La mise en page repose sur CSS Grid et des variables CSS qui centralisent les couleurs et les espacements.",
    tags: ["HTML5", "CSS Grid", "Variables CSS", "Responsive"],
    points: [
      "Cartes produits alignees avec CSS Grid",
      "Palette centralisee dans des variables CSS",
      "Passage a une colonne sur mobile"
    ]
  },
  quiz: {
    title: "Quiz Culture",
    category: "JavaScript",
    image: "images/projet-quiz.svg",
    alt: "Apercu du projet Quiz Culture : question a choix multiples et score de 3 sur 5",
    description: "Quiz Culture pose une serie de questions a choix multiples avec un chronometre. Le score s'affiche a la fin et l'utilisateur peut recommencer une partie.",
    tags: ["JavaScript", "Evenements", "DOM", "Tableaux"],
    points: [
      "Gestion des clics avec addEventListener",
      "Calcul du score et affichage du resultat final",
      "Reinitialisation complete d'une nouvelle partie"
    ]
  }
};

/* 2. Light / dark theme */
function readStoredTheme() {
  try {
    var stored = localStorage.getItem("theme");
    return stored === "dark" || stored === "light" ? stored : null;
  } catch (error) {
    // Storage can be blocked (private mode): fall back to the system preference.
    console.warn("Theme preference unavailable:", error);
    return null;
  }
}

function initTheme() {
  var root = document.documentElement;
  var toggle = document.getElementById("theme-toggle");
  if (!toggle) return;

  var mediaQuery = window.matchMedia("(prefers-color-scheme: dark)");

  function applyTheme(theme) {
    root.setAttribute("data-theme", theme);
    var isDark = theme === "dark";
    toggle.setAttribute("aria-pressed", String(isDark));
    toggle.setAttribute("aria-label", isDark ? "Activer le theme clair" : "Activer le theme sombre");
  }

  applyTheme(root.getAttribute("data-theme") === "dark" ? "dark" : "light");

  toggle.addEventListener("click", function () {
    var next = root.getAttribute("data-theme") === "dark" ? "light" : "dark";
    applyTheme(next);
    try {
      localStorage.setItem("theme", next);
    } catch (error) {
      console.warn("Theme not saved:", error);
    }
  });

  mediaQuery.addEventListener("change", function (event) {
    if (readStoredTheme() === null) {
      applyTheme(event.matches ? "dark" : "light");
    }
  });
}

/* 3. Mobile navigation menu */
function initMobileMenu() {
  var toggle = document.getElementById("menu-toggle");
  var nav = document.getElementById("menu-principal");
  if (!toggle || !nav) return;

  function setMenu(open) {
    nav.classList.toggle("open", open);
    toggle.setAttribute("aria-expanded", String(open));
    toggle.setAttribute("aria-label", open ? "Fermer le menu de navigation" : "Ouvrir le menu de navigation");
  }

  toggle.addEventListener("click", function () {
    setMenu(!nav.classList.contains("open"));
  });

  nav.addEventListener("click", function (event) {
    if (event.target.closest("a")) setMenu(false);
  });

  document.addEventListener("keydown", function (event) {
    if (event.key === "Escape" && nav.classList.contains("open")) {
      setMenu(false);
      toggle.focus();
    }
  });

  document.addEventListener("click", function (event) {
    if (!nav.classList.contains("open")) return;
    if (!nav.contains(event.target) && !toggle.contains(event.target)) setMenu(false);
  });

  window.addEventListener("resize", function () {
    if (window.innerWidth > 820 && nav.classList.contains("open")) setMenu(false);
  });
}

/* 4. Project filters */
function initFilters() {
  var buttons = Array.prototype.slice.call(document.querySelectorAll(".filter-btn"));
  var cards = Array.prototype.slice.call(document.querySelectorAll(".project-card"));
  var counter = document.getElementById("filtre-compteur");
  if (!buttons.length || !cards.length) return;

  function applyFilter(filter) {
    var visible = 0;
    cards.forEach(function (card) {
      var match = filter === "tous" || card.dataset.category === filter;
      card.hidden = !match;
      if (match) visible += 1;
    });
    buttons.forEach(function (button) {
      var active = button.dataset.filter === filter;
      button.classList.toggle("active", active);
      button.setAttribute("aria-pressed", String(active));
    });
    if (counter) {
      counter.textContent = visible + (visible > 1 ? " projets affiches" : " projet affiche");
    }
  }

  buttons.forEach(function (button) {
    button.addEventListener("click", function () {
      applyFilter(button.dataset.filter);
    });
  });
}

/* 5. Project detail dialog */
function initProjectDialog() {
  var dialog = document.getElementById("projet-dialog");
  if (!dialog || typeof dialog.showModal !== "function") return;

  var image = document.getElementById("dialog-image");
  var category = document.getElementById("dialog-category");
  var title = document.getElementById("dialog-title");
  var description = document.getElementById("dialog-description");
  var tagsList = document.getElementById("dialog-tags");
  var pointsList = document.getElementById("dialog-points");
  var closeButton = document.getElementById("dialog-close");

  function fillList(list, items) {
    list.textContent = "";
    items.forEach(function (item) {
      var li = document.createElement("li");
      li.textContent = item;
      list.appendChild(li);
    });
  }

  document.querySelectorAll(".btn-detail").forEach(function (button) {
    button.addEventListener("click", function () {
      var project = PROJECTS[button.dataset.project];
      if (!project) return;
      image.src = project.image;
      image.alt = project.alt;
      category.textContent = project.category;
      title.textContent = project.title;
      description.textContent = project.description;
      fillList(tagsList, project.tags);
      fillList(pointsList, project.points);
      dialog.showModal();
    });
  });

  closeButton.addEventListener("click", function () {
    dialog.close();
  });

  // A click on the backdrop (outside the content) closes the dialog.
  dialog.addEventListener("click", function (event) {
    if (event.target === dialog) dialog.close();
  });
}

/* 6. Contact form validation */
function initContactForm() {
  var form = document.getElementById("contact-form");
  if (!form) return;

  var status = document.getElementById("form-status");
  var emailPattern = /^[^\s@]+@[^\s@]+\.[^\s@]{2,}$/;

  var rules = {
    nom: function (value) {
      return value.trim().length >= 2 ? "" : "Merci d'indiquer votre nom (2 caracteres minimum).";
    },
    email: function (value) {
      if (!value.trim()) return "Merci d'indiquer votre adresse email.";
      return emailPattern.test(value.trim()) ? "" : "L'adresse email n'est pas valide (exemple : nom@domaine.fr).";
    },
    sujet: function (value) {
      return value ? "" : "Merci de choisir un sujet.";
    },
    message: function (value) {
      return value.trim().length >= 10 ? "" : "Le message doit contenir au moins 10 caracteres.";
    }
  };

  function showError(field, message) {
    var input = form.elements[field];
    var errorBox = document.getElementById(field + "-erreur");
    if (message) {
      input.setAttribute("aria-invalid", "true");
    } else {
      input.removeAttribute("aria-invalid");
    }
    if (errorBox) errorBox.textContent = message;
    return !message;
  }

  function validateField(field) {
    return showError(field, rules[field](form.elements[field].value));
  }

  Object.keys(rules).forEach(function (field) {
    var input = form.elements[field];
    input.addEventListener("blur", function () {
      validateField(field);
    });
    input.addEventListener("input", function () {
      // Once the user corrects a field, clear its error immediately.
      if (input.getAttribute("aria-invalid") === "true") validateField(field);
    });
  });

  form.addEventListener("submit", function (event) {
    event.preventDefault();
    status.className = "form-status";
    status.textContent = "";

    var firstInvalid = null;
    Object.keys(rules).forEach(function (field) {
      var valid = validateField(field);
      if (!valid && !firstInvalid) firstInvalid = form.elements[field];
    });

    if (firstInvalid) {
      status.classList.add("error");
      status.textContent = "Le formulaire contient des erreurs. Merci de corriger les champs signales.";
      firstInvalid.focus();
      return;
    }

    status.classList.add("success");
    status.textContent = "Merci " + form.elements.nom.value.trim() + " ! Votre message a bien ete pris en compte (demonstration).";
    form.reset();
  });
}

/* 7. Reveal animations, active nav link and back to top */
function initReveal() {
  var elements = Array.prototype.slice.call(document.querySelectorAll(".reveal"));
  var reduceMotion = window.matchMedia("(prefers-reduced-motion: reduce)").matches;

  if (!("IntersectionObserver" in window) || reduceMotion) {
    elements.forEach(function (element) {
      element.classList.add("visible");
    });
    return;
  }

  var observer = new IntersectionObserver(function (entries) {
    entries.forEach(function (entry) {
      if (entry.isIntersecting) {
        entry.target.classList.add("visible");
        observer.unobserve(entry.target);
      }
    });
  }, { threshold: 0.12, rootMargin: "0px 0px -40px 0px" });

  elements.forEach(function (element, index) {
    element.style.transitionDelay = Math.min(index % 3, 2) * 70 + "ms";
    observer.observe(element);
  });
}

function initScrollSpy() {
  var links = Array.prototype.slice.call(document.querySelectorAll(".nav-link"));
  var sections = links
    .map(function (link) {
      return document.querySelector(link.getAttribute("href"));
    })
    .filter(Boolean);

  if (!sections.length || !("IntersectionObserver" in window)) return;

  var observer = new IntersectionObserver(function (entries) {
    entries.forEach(function (entry) {
      if (!entry.isIntersecting) return;
      links.forEach(function (link) {
        var isActive = link.getAttribute("href") === "#" + entry.target.id;
        link.classList.toggle("active", isActive);
        if (isActive) {
          link.setAttribute("aria-current", "true");
        } else {
          link.removeAttribute("aria-current");
        }
      });
    });
  }, { rootMargin: "-45% 0px -50% 0px", threshold: 0 });

  sections.forEach(function (section) {
    observer.observe(section);
  });
}

function initBackToTop() {
  var button = document.getElementById("back-to-top");
  var header = document.getElementById("entete");
  if (!button) return;

  function onScroll() {
    var scrolled = window.scrollY > 420;
    button.classList.toggle("visible", scrolled);
    button.setAttribute("aria-hidden", String(!scrolled));
    button.tabIndex = scrolled ? 0 : -1;
    if (header) header.classList.toggle("scrolled", window.scrollY > 8);
  }

  window.addEventListener("scroll", onScroll, { passive: true });
  onScroll();

  button.addEventListener("click", function () {
    var reduceMotion = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    window.scrollTo({ top: 0, behavior: reduceMotion ? "auto" : "smooth" });
  });
}

function initFooterYear() {
  var year = document.getElementById("annee");
  if (year) year.textContent = String(new Date().getFullYear());
}
