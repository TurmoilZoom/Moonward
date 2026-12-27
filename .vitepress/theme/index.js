import '@fontsource-variable/jost/wght.css'
import DefaultTheme from 'vitepress/theme-without-fonts'
import ChangelogPage from './components/ChangelogPage.vue'
import DocStub from './components/DocStub.vue'
import DocsIndex from './components/DocsIndex.vue'
import DownloadPage from './components/DownloadPage.vue'
import FeaturesPage from './components/FeaturesPage.vue'
import HomePage from './components/HomePage.vue'
import ReleasePage from './components/ReleasePage.vue'
import Layout from './Layout.vue'
import './styles/base.css'

export default {
  extends: DefaultTheme,
  Layout,
  enhanceApp({ app }) {
    app.component('ChangelogPage', ChangelogPage)
    app.component('DocStub', DocStub)
    app.component('DocsIndex', DocsIndex)
    app.component('DownloadPage', DownloadPage)
    app.component('FeaturesPage', FeaturesPage)
    app.component('HomePage', HomePage)
    app.component('ReleasePage', ReleasePage)
  },
}
